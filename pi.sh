#!/usr/bin/env bash
#
# Provision, deploy and feed the MultiSudoku backend on the Raspberry Pi.
#
# One script for everything that happens on the other machine: shipping the source, building the
# image there, starting and stopping the stack, and moving the database in both directions. The
# database is the reason this exists in the form it does — the store is the 3.1M-puzzle corpus,
# which is far too big to live in the image and far too slow to rate on a Pi, so it is built and
# rated on the development machine and pushed up as a file.
#
# Run it from Git Bash on Windows, or from any shell on Linux. Key-based ssh to the Pi has to work
# without a prompt.
#
# The Pi already hosts other things. Everything here is confined to $PI_PATH, the 'multisudoku'
# compose project and the 'multisudoku_data' volume, and a deploy refuses to touch a directory that
# belongs to something else.

set -euo pipefail

PI_HOST="${PI_HOST:-AndromedaPI}"
PI_USER="${PI_USER:-pascal}"
PI_PATH="${PI_PATH:-/opt/multisudoku}"
PI_PORT="${PI_PORT:-8081}"

# Loopback, because cloudflared dials it there and nothing else needs to reach it. Both UIs are
# served by the host itself now, from the same origin as the API, so there is no longer anything on
# another machine that has to talk to this port: a browser goes to the hostname and the tunnel does
# the rest. Publishing it to the LAN as well is possible with --bind 0.0.0.0 and is a decision
# rather than a default; see warn_exposure.
PI_BIND="${PI_BIND:-127.0.0.1}"

# Everything below is named relative to the repository, not to wherever the shell happens to be.
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# The store is two files. The corpus is authored here and shipped up; the user store is made where
# it is played and comes back only to be looked at. Everything below keeps them apart, and nothing
# here ever sends the second one anywhere.
CORPUS_NAME='multisudoku.db'
USER_NAME='multisudoku.user.db'

# Where a database on this machine is: the directory PuzzleDatabase.ResolvePath and
# UserDatabase.ResolvePath fall back to when no environment variable names a file (LocalStore in
# src/Data). It used to be beside a built assembly, which made it a list of build output
# directories to keep in step with the target framework — and the upgrade to .NET 10 moved the
# store out from under the API while this list was being updated.
LOCAL_DB_DIR="$ROOT/data"

# Where the api host on *this* machine listens, matching $script:ApiPort in scripts/common.ps1. It
# is the only process here that holds a store open, so it is the one thing the pulls have to ask
# about before they overwrite one.
LOCAL_API_PORT="${LOCAL_API_PORT:-5199}"

PROJECT='multisudoku'
VOLUME="${PROJECT}_data"
IMAGE='multisudoku-api:latest'
CONTAINER_DB="/data/$CORPUS_NAME"
CONTAINER_USER_DB="/data/$USER_NAME"
STAGE="$PI_PATH/.staging"

TARGET="$PI_USER@$PI_HOST"
COMPOSE="cd '$PI_PATH' && docker compose -f deploy/docker-compose.yml"

# ------------------------------------------------------------------ output

step()   { printf '\n==> %s\n' "$*"; }
detail() { printf '    %s\n' "$*"; }
warn()   { printf '!!  %s\n' "$*" >&2; }
die()    { printf '!!  %s\n' "$*" >&2; exit 1; }

# ------------------------------------------------------------------ remote plumbing

# No tty and no password prompt: a script that hangs waiting for input on a machine nobody is
# looking at is worse than one that fails.
remote() { ssh -o BatchMode=yes "$TARGET" "$@"; }

compose() { remote "$COMPOSE ${PROFILES:+$PROFILES }$*"; }

require_ssh() {
  remote -o ConnectTimeout=10 true 2>/dev/null ||
    die "Cannot reach $TARGET over ssh. Key-based login has to work without a prompt."
}

require_docker() {
  remote 'command -v docker >/dev/null' ||
    die "docker is not installed on $PI_HOST, or $PI_USER cannot run it."
  remote 'docker compose version >/dev/null 2>&1' ||
    die "docker compose v2 is not available to $PI_USER on $PI_HOST."
}

# Not only "is something there" but "is it ours". Every other command drives docker compose against
# that file, and pointing compose at a neighbour's project is how you stop somebody else's database.
require_deployed() {
  remote "test -f '$PI_PATH/deploy/docker-compose.yml' && grep -q '^name: $PROJECT' '$PI_PATH/deploy/docker-compose.yml'" ||
    die "No $PROJECT deployment at $PI_PATH on $PI_HOST. Run: ./pi.sh deploy"
}

# The Pi is shared. Nothing here may touch a container, network, volume or port that is not ours,
# so the two questions worth asking before a deploy are asked out loud.
require_free_port() {
  local holder
  holder="$(remote "ss -ltn 2>/dev/null | awk '{print \$4}' | grep -E '[:.]$PI_PORT\$' | head -1" | tr -d '[:space:]')"
  [ -z "$holder" ] && return 0

  # Ours already, from a previous deploy: that is the normal case for a redeploy.
  remote "docker ps --filter name=${PROJECT}-api-1 --format '{{.Names}}'" | grep -q "${PROJECT}-api-1" && return 0

  die "Port $PI_PORT on $PI_HOST is held by something that is not ours ($holder). Pick another with --port."
}

# A full disk on a shared machine is the most plausible way this deployment damages its neighbour:
# postgres does not cope with one. Asked before anything large is written, with room to spare.
require_space() {
  local needed_mb="$1" free_mb
  free_mb="$(remote "df -Pm '$PI_PATH' 2>/dev/null || df -Pm /" | awk 'NR==2 {print $4}')"

  [ -n "$free_mb" ] || return 0
  [ "$free_mb" -gt "$needed_mb" ] ||
    die "Only ${free_mb} MB free on $PI_HOST and this needs about ${needed_mb} MB. Refusing: the disk is shared."
}

# A typo in PI_PATH could point at somebody else's deployment, and deploying deletes directories
# before unpacking. So the target has to be empty or recognisably ours; anything else is refused.
# Looking only for our own marker would let a neighbour that keeps its compose file elsewhere
# through.
require_ours() {
  local claim verdict
  claim="if [ ! -d '$PI_PATH' ]; then echo EMPTY;"
  claim="$claim elif [ \$(ls -A '$PI_PATH' 2>/dev/null | wc -l) -eq 0 ]; then echo EMPTY;"
  claim="$claim elif [ -f '$PI_PATH/deploy/docker-compose.yml' ] && grep -q '^name: $PROJECT' '$PI_PATH/deploy/docker-compose.yml'; then echo OURS;"
  claim="$claim else echo FOREIGN; fi"

  verdict="$(remote "$claim" | tr -d '[:space:]')"
  case "$verdict" in
    EMPTY) detail 'target directory: empty, will be provisioned' ;;
    OURS)  detail "target directory: an existing $PROJECT deployment" ;;
    *)     die "$PI_PATH on $PI_HOST is not a '$PROJECT' deployment ($verdict). Refusing to touch it." ;;
  esac
}

wait_healthy() {
  local attempt status
  for attempt in $(seq 1 40); do
    status="$(remote "docker inspect --format '{{.State.Health.Status}}' ${PROJECT}-api-1 2>/dev/null" | tr -d '[:space:]' || true)"
    [ "$status" = healthy ] && return 0
    sleep 3
  done

  warn 'The container did not report healthy. Last 40 log lines:'
  compose 'logs --tail 40 api' || true
  return 1
}

# The store as the API sees it, which is also the cheapest proof that a pushed database is really
# there.
show_store() {
  remote "curl -fsS http://127.0.0.1:$PI_PORT/api/health" && echo
  compose 'exec -T api dotnet /app/cli/multisudoku.dll db' || true
}

# What else lives on this machine, and the proof that none of it is ours to touch. Everything this
# script does is confined to the $PROJECT compose project, its own network and volume, $PI_PATH and
# one port; this is how you check that claim rather than take it on trust.
show_neighbours() {
  local others
  others="$(remote "docker ps -a --format '{{.Label \"com.docker.compose.project\"}}' | sort -u | grep -v '^$PROJECT\$' | grep -v '^\$' | tr '\n' ' '")"

  if [ -n "$(printf '%s' "$others" | tr -d '[:space:]')" ]; then
    detail "sharing this Pi with: $others(untouched by everything here)"
  fi
}

neighbours() {
  require_ssh

  step "What runs on $PI_HOST"
  remote "docker ps --format 'table {{.Names}}\t{{.Status}}\t{{.Ports}}'"

  step 'Ports in use'
  remote "ss -ltn | awk 'NR>1 {print \$4}' | sort -u | tr '\n' ' '"
  echo
  detail "this deployment wants $PI_PORT"

  step 'Docker networks and volumes'
  remote "docker network ls --format '{{.Name}}' | tr '\n' ' '"
  remote "docker volume ls --format '{{.Name}}' | tr '\n' ' '"
  echo
  detail "ours are ${PROJECT}_default and $VOLUME; nothing here reads or writes any other"

  step 'Headroom'
  remote "nproc | tr -d '\n'; echo -n ' cores, '; free -m | awk 'NR==2 {printf \"%s MB free of %s, \", \$7, \$2}'; df -Pm / | awk 'NR==2 {printf \"%.0f GB disk free\n\", \$4/1024}'"
  detail "the container is capped at 3 cores and 4 GB, so a rating run always leaves one core free"
}

human_size() {
  awk -v b="$1" 'BEGIN { if (b > 1073741824) printf "%.1f GB", b / 1073741824; else printf "%.1f MB", b / 1048576 }'
}

size_of() { wc -c < "$1" | tr -d '[:space:]'; }

# ------------------------------------------------------------------ the database

# Both directions stop the API first. A SQLite file swapped under a running process is a corrupt
# file, and one copied out from under a running process can hold half a transaction. The stop is
# kept as short as the work allows: pulling copies to a staging file on the Pi's own disk and
# starts the API again before the slow part over the network.

# The local file of this name. Fails when there is none, so that each caller can say so in its own
# words.
find_local() {
  local name="$1"

  [ -f "$LOCAL_DB_DIR/$name" ] && { printf '%s\n' "$LOCAL_DB_DIR/$name"; return 0; }
  return 1
}

# Where to put a file of this name that is not there yet: where the api and the cli look for one, so
# that pulling is enough to make them read it.
target_local() {
  mkdir -p "$LOCAL_DB_DIR"
  printf '%s\n' "$LOCAL_DB_DIR/$1"
}

# The corpus to send up when no file was named.
local_db() {
  [ -n "${MULTISUDOKU_DB:-}" ] && { printf '%s\n' "$MULTISUDOKU_DB"; return 0; }
  find_local "$CORPUS_NAME"
}

# Where a pulled corpus goes when no file was named: over the one that is there, else somewhere the
# local api would read it.
local_db_target() {
  [ -n "${MULTISUDOKU_DB:-}" ] && { printf '%s\n' "$MULTISUDOKU_DB"; return 0; }
  local_db && return 0
  target_local "$CORPUS_NAME"
}

# Where a pulled user store goes when no file was named. Beside the corpus this machine runs on,
# failing anything better: both default to a file next to the executing assembly, so keeping the
# pair in one directory is what makes the local api read the one that was just pulled.
local_user_db_target() {
  local corpus

  [ -n "${MULTISUDOKU_USER_DB:-}" ] && { printf '%s\n' "$MULTISUDOKU_USER_DB"; return 0; }
  find_local "$USER_NAME" && return 0

  corpus="$(local_db)" && { printf '%s\n' "$(dirname "$corpus")/$USER_NAME"; return 0; }

  target_local "$USER_NAME"
}

assert_sqlite() {
  local file="$1"
  [ -f "$file" ] || die "No such file: $file"
  [ "$(head -c 15 "$file")" = 'SQLite format 3' ] ||
    die "$file does not look like a SQLite database."
}

# The same file, whatever spelling it was given in. The target of a pull may not exist yet, so it is
# the directory that is resolved and the name that is put back on the end.
abs_path() {
  local dir base

  dir="$(dirname "$1")"
  base="$(basename "$1")"

  [ -d "$dir" ] || { printf '%s
' "$1"; return 0; }
  printf '%s/%s
' "$(cd "$dir" && pwd -P)" "$base"
}

# Refuses to replace a store the api host on this machine has open.
#
# SQLite holds the file for as long as that host is up, and replacing it underneath is not the
# no-op it looks like: on Windows the rename fails outright, and where it succeeds the running
# process goes on serving the pages it had already read. The second is the one worth a guard — the
# pull reports success, the app shows the old data, and nothing anywhere says why.
#
# Asked of the port rather than of the file, because "is this file open" has no portable answer and
# the process that would have it open is the one thing here with a well-known address. A file the
# local host could not be reading is nobody's business, so this only fires on the paths it resolves:
# the search path it shares with PuzzleDatabase.ResolvePath, and whatever an environment variable
# overrode that with.
#
# A push asks the same question for the opposite reason, and names itself as the fourth argument so
# that the refusal says the right thing: it replaces nothing here, but a running host keeps its
# latest writes in the -wal beside the file, and the push sends the file alone.
require_store_free() {
  local file="$1" name="$2" override="${3:-}" purpose="${4:-pull}" target dir

  # Nothing running, nothing to protect. Short, because this is on the way to a transfer that is
  # about to spend far longer than two seconds anyway.
  curl -fsS --max-time 2 "http://localhost:$LOCAL_API_PORT/api/health" >/dev/null 2>&1 || return 0

  target="$(abs_path "$file")"

  [ "$target" = "$(abs_path "$LOCAL_DB_DIR/$name")" ] && store_in_use "$file" "$purpose"

  if [ -n "$override" ] && [ "$target" = "$(abs_path "$override")" ]; then
    store_in_use "$file" "$purpose"
  fi

  return 0
}

store_in_use() {
  warn "The api host on this machine is up on port $LOCAL_API_PORT, and it holds $1 open."

  if [ "${2:-pull}" = push ]; then
    warn 'Its latest writes are in the write-ahead log beside the file, not in the file, and a'
    warn 'push sends the file alone: the Pi would get the store as it was at the last checkpoint,'
    warn 'which can be hours ago, and nothing would say so.'
    warn ''
    warn 'Stop it and run this again:   ./stop_local.ps1'
    die 'Refusing to push a store that is in use.'
  fi

  warn 'Replacing it now would either fail outright or be quietly ignored by the running host,'
  warn 'which would go on serving what it had already read — a pull that reports success and'
  warn 'changes nothing you can see.'
  warn ''
  warn 'Stop it and run this again:   ./stop_local.ps1'
  warn 'Or write the copy elsewhere:  name a file as the last argument'
  die 'Refusing to replace a store that is in use.'
}

# Folds a write-ahead log left beside a local store into the store itself, so that the file a push
# sends is the whole of it.
#
# A stopped host is not enough on its own: ./stop_local.ps1 asks the host to close, but kills it when
# it will not, a host started by hand may have been ended any old way, and a killed process leaves
# its -wal behind. The data in it is committed and SQLite reads
# it back on the next open, so nothing here ever notices — until the file is copied without it, and
# the Pi is sent the store as it was at the last checkpoint while this machine goes on answering
# every question with the writes since.
#
# One clean open and close through the CLI checkpoints the log and deletes it, the same trick the
# pulls use on the Pi. A log still there afterwards is a refusal, not a warning: the one thing this
# guards against is a push that reports success and ships the wrong store.
checkpoint_local() {
  local file="$1" wal="$1-wal" dll=''

  [ -s "$wal" ] || return 0

  for dll in "$ROOT"/src/Cli/bin/{Debug,Release}/net11.0/multisudoku.dll; do
    [ -f "$dll" ] && break
    dll=''
  done

  [ -n "$dll" ] ||
    die "$file has unsaved writes in $(basename "$wal"), and there is no built CLI to fold them in. Run: dotnet build MultiSudoku.sln"

  step "Folding $(basename "$wal") ($(human_size "$(size_of "$wal")")) into $(basename "$file")"
  detail 'A host that was killed rather than closed leaves its latest writes there, and a push sends the file alone.'

  local target="$file"
  command -v cygpath >/dev/null 2>&1 && target="$(cygpath -w "$file")"

  dotnet "$dll" db --db "$target" >/dev/null ||
    die "The CLI could not open $file to checkpoint it."

  [ -s "$wal" ] &&
    die "$(basename "$wal") is still there after a clean open and close. Something else has $file open."

  return 0
}

push_db() {
  local file="${1:-}"

  if [ -z "$file" ]; then
    file="$(local_db)" ||
      die "No corpus here. Looked in: $LOCAL_DB_DIR. Set MULTISUDOKU_DB, or name the file."
  fi

  assert_sqlite "$file"
  require_store_free "$file" "$CORPUS_NAME" "${MULTISUDOKU_DB:-}" push
  checkpoint_local "$file"
  require_ssh
  require_deployed

  # Twice the file plus a gigabyte: the volume holds the new store while the old one is still on
  # the disk, and the machine needs somewhere to breathe afterwards.
  require_space "$(( $(size_of "$file") / 1048576 * 2 + 1024 ))"

  step "Pushing $file ($(human_size "$(size_of "$file")")) to $PI_HOST"
  [ -n "${1:-}" ] || detail 'The corpus this machine runs on. Name a file to push a different one.'
  detail 'Compressed on the way, so the wire sees rather less than that.'
  detail 'The user store on the Pi is a separate file and is not touched by this.'
  detail 'The API is down from here until the transfer finishes.'

  compose 'stop api' >/dev/null

  # Into the volume through a throwaway container rather than onto the host filesystem: the volume
  # is root-owned on the Pi, and this way needs no sudo. The -wal and -shm beside the old database
  # go in the same breath — they describe the file being replaced, and left behind they would be
  # applied to the new one.
  local receive
  receive="gunzip -c | docker run --rm -i --user root -v '$VOLUME':/data --entrypoint sh '$IMAGE'"
  receive="$receive -c 'cat > $CONTAINER_DB && rm -f ${CONTAINER_DB}-wal ${CONTAINER_DB}-shm && chown app:app $CONTAINER_DB'"

  if ! gzip -c "$file" | remote "$receive"; then
    compose 'start api' >/dev/null || true
    die 'The transfer failed. The API is running again on whatever was there before.'
  fi

  step 'Starting the API'
  compose 'start api' >/dev/null
  wait_healthy || die 'The API did not come back up.'

  step 'The store on the Pi now holds'
  show_store
}

pull_db() {
  local file="${1:-}"
  local defaulted=no

  if [ -z "$file" ]; then
    file="$(local_db_target)"
    defaulted=yes
  fi

  # The same guard the user pull has, and for the same reason: this one is gigabytes and stops the
  # Pi's API while it runs, so discovering afterwards that it landed on an open file is worse here.
  require_store_free "$file" "$CORPUS_NAME" "${MULTISUDOKU_DB:-}"

  require_ssh
  require_deployed

  step "Pulling the corpus from $PI_HOST into $file"
  [ "$defaulted" = yes ] && detail 'The corpus this machine runs on. Name a file to write elsewhere.'
  [ -f "$file" ] && detail 'It exists and will be replaced. The api host here would have been refused above.'

  compose 'stop api' >/dev/null

  # One clean open and close of the stopped store checkpoints the write-ahead log into the database
  # file and removes it, so what gets copied is the whole store in one file rather than a main file
  # plus a log nobody remembered to bring along. 'db' is simply the cheapest command that opens it.
  detail 'Checkpointing the write-ahead log'
  compose 'run --rm -T --entrypoint dotnet api /app/cli/multisudoku.dll db' >/dev/null || true

  # Onto the Pi's own disk first, so the API can come back up before the slow part. NVMe to NVMe
  # this is seconds even for a few gigabytes.
  detail 'Copying it out of the volume'

  # A floor rather than a measurement: the store is about to be copied beside itself, and the size
  # of it is not known until it has been. Four gigabytes is comfortably more than the 3.1M corpus
  # and still refuses on a disk that is nearly full, which is the case that matters on a shared
  # machine.
  require_space 4096
  remote "mkdir -p '$STAGE'"
  compose "cp api:$CONTAINER_DB '$STAGE/multisudoku.db'" >/dev/null

  compose 'start api' >/dev/null
  detail 'The API is back up; the transfer from here on costs it nothing.'

  # Written beside the target and moved into place at the end, rather than straight over it: the
  # default target is the store this machine runs on, and a transfer that dies half way through
  # must not be able to take it down with it. The -wal and -shm go with the file they describe, for
  # the same reason the push deletes them on the Pi.
  local incoming="$file.incoming"

  step "Transferring $(human_size "$(remote "wc -c < '$STAGE/multisudoku.db'" | tr -d '[:space:]')")"

  if ! remote "gzip -c '$STAGE/multisudoku.db'" | gunzip -c > "$incoming"; then
    rm -f "$incoming"
    die "The transfer failed. $file is untouched."
  fi

  remote "rm -f '$STAGE/multisudoku.db'"

  assert_sqlite "$incoming"
  rm -f "$file-wal" "$file-shm"
  mv -f "$incoming" "$file"

  step "Wrote $file ($(human_size "$(size_of "$file")"))"
  detail 'There is no backup job yet, so this is the only copy that is not on the Pi.'
}

# One direction only, and on purpose. The Pi's user store is the original — it is written where the
# puzzles are actually played — so there is nothing here worth sending up, and a push-db-user would
# exist only to overwrite the one thing in the deployment that cannot be made again. Copying it down
# to read it is cheap and cannot hurt anything; copying one up is a data-loss bug waiting for a
# tired evening.
pull_db_user() {
  local file="${1:-}"
  local defaulted=no

  if [ -z "$file" ]; then
    file="$(local_user_db_target)"
    defaulted=yes
  fi

  # Before the ssh, the stop and the transfer: the one failure this can have that does not announce
  # itself is landing on a file the local api host already has open, and it costs nothing to ask.
  require_store_free "$file" "$USER_NAME" "${MULTISUDOKU_USER_DB:-}"

  require_ssh
  require_deployed

  # Asked before the API is stopped rather than after: a store that is not there yet is a fresh
  # deployment nobody has played on, which is an answer rather than an error. Through a throwaway
  # container, the way the push writes, because the volume is not on the Pi's own filesystem. As the
  # image's own user rather than root: the file belongs to it, and nothing here needs more than that.
  remote "docker run --rm -v '$VOLUME':/data --entrypoint sh '$IMAGE' -c 'test -f $CONTAINER_USER_DB'" ||
    die "No user store on $PI_HOST yet. The api host makes one on its first start."

  step "Pulling the user store from $PI_HOST into $file"
  [ "$defaulted" = yes ] && detail 'Where the local api and cli read one. Name a file to write elsewhere.'
  [ -f "$file" ] && detail 'It exists and will be replaced. The api host here would have been refused above.'

  # Kilobytes rather than gigabytes, so this skips both the staging file and the compression that
  # pull-db needs and simply streams the bytes. The stop is still here and is still the point: a few
  # seconds of downtime is what makes the copy a whole file rather than one caught mid-transaction.
  detail 'The API is down for a moment; a record of solves is small.'
  compose 'stop api' >/dev/null

  # Opening and closing the stopped store checkpoints its write-ahead log into the file, so what
  # gets copied is the whole thing. 'db' reads both stores and is the cheapest command that does.
  compose 'run --rm -T --entrypoint dotnet api /app/cli/multisudoku.dll db' >/dev/null || true

  local incoming="$file.incoming"

  if ! remote "docker run --rm -v '$VOLUME':/data --entrypoint sh '$IMAGE' -c 'cat $CONTAINER_USER_DB'" > "$incoming"; then
    rm -f "$incoming"
    compose 'start api' >/dev/null || true
    die "The transfer failed. $file is untouched and the API is running again."
  fi

  compose 'start api' >/dev/null

  assert_sqlite "$incoming"
  rm -f "$file-wal" "$file-shm"
  mv -f "$incoming" "$file"

  step "Wrote $file ($(human_size "$(size_of "$file")"))"
  detail 'A copy to read, not a backup to restore from: nothing here pushes one back up.'
  detail "Point the cli at it with --user-db '$file'."
}

# The other half of a backup, and the half that decides whether the first half was worth running.
# Takes what the nightly job produced — a gzipped copy of either store, downloaded from the FTP
# target — and puts it back. push-db is the same motion for a corpus authored here; this one exists
# because the file you are holding at that moment is a backup artefact with a stamp in its name, and
# because the user store, which push-db deliberately refuses to touch, is the one you would actually
# be restoring.
#
# Test it on something that does not matter before you need it on something that does. An untested
# restore is a belief, not a backup.
restore_db() {
  local file='' which='' target reply receive

  while [ $# -gt 0 ]; do
    case "$1" in
      --user)   which=user ;;
      --corpus) which=corpus ;;
      -*) die "Unknown option for restore-db: $1" ;;
      *)  file="$1" ;;
    esac
    shift
  done

  [ -n "$file" ] || die 'usage: ./pi.sh restore-db <file.db.gz> [--user | --corpus]'
  [ -f "$file" ] || die "No such file: $file"

  # The stamped names the backup job writes say which store they came out of, so the common case
  # needs no flag and cannot be got wrong by typing the wrong one.
  if [ -z "$which" ]; then
    case "$(basename "$file")" in
      multisudoku-user-*)   which=user ;;
      multisudoku-corpus-*) which=corpus ;;
      *) die "Cannot tell from the name which store $file belongs in. Say --user or --corpus." ;;
    esac
  fi

  if [ "$which" = user ]; then
    target="$CONTAINER_USER_DB"
  else
    target="$CONTAINER_DB"
  fi

  require_ssh
  require_deployed

  # Read the archive before touching the Pi: a truncated download or the wrong file entirely should
  # cost nothing but this check. gunzip of a plain .db file would fail, so it is offered either way.
  step "Checking $file"
  if [ "${file%.gz}" != "$file" ]; then
    [ "$(gunzip -c "$file" 2>/dev/null | head -c 15)" = 'SQLite format 3' ] ||
      die "$file does not unpack into a SQLite database."
    detail 'A gzipped SQLite database, which is what the backup job writes.'
  else
    assert_sqlite "$file"
    detail 'An uncompressed SQLite database.'
  fi

  require_space "$(( $(size_of "$file") / 1048576 * 4 + 1024 ))"

  # The one genuinely irreversible thing in this script. The user store is not reproducible from
  # anything, so replacing it is a decision that gets asked out loud, with the name of what is
  # about to be overwritten in the question.
  if [ "$which" = user ]; then
    warn 'This REPLACES the user store on the Pi: every player, session and solve recorded there'
    warn 'since the backup you are restoring was taken. There is no copy of what it replaces.'
  else
    warn 'This REPLACES the corpus on the Pi, ratings and all. The user store is not touched.'
  fi
  printf '    Restore %s into %s on %s? [y/N] ' "$(basename "$file")" "$target" "$PI_HOST"
  read -r reply
  case "$reply" in [yY]*) ;; *) step 'Nothing was changed.'; return 0 ;; esac

  step "Restoring $(basename "$file") into $target"
  detail 'The API is down from here until the transfer finishes.'
  compose 'stop api' >/dev/null

  # The same receive as push_db, and the -wal and -shm go for the same reason: they describe the
  # file being replaced, and left behind they would be applied to the one arriving.
  receive="gunzip -c | docker run --rm -i --user root -v '$VOLUME':/data --entrypoint sh '$IMAGE'"
  receive="$receive -c 'cat > $target && rm -f ${target}-wal ${target}-shm && chown app:app $target'"

  if [ "${file%.gz}" != "$file" ]; then
    cat "$file" | remote "$receive"
  else
    gzip -c "$file" | remote "$receive"
  fi || {
    compose 'start api' >/dev/null || true
    die 'The transfer failed. The API is running again on whatever was there before.'
  }

  step 'Starting the API'
  compose 'start api' >/dev/null
  wait_healthy || die 'The API did not come back up.'

  step 'The store on the Pi now holds'
  show_store
}

# ------------------------------------------------------------------ the crontab

# Put one line of ours in the Pi's crontab, replacing the one that ends with the same marker; an
# empty line only takes the old one out.
#
# The crontab is shared, so it is read, edited here, and written back whole — and then checked line
# by line to prove that the only thing that changed is ours. A job that silently ate the neighbour's
# backup job would be a particularly bleak way to lose data.
set_cron_line() {
  local mark="$1" line="$2" before after crontab_file survivors='' entry

  # Having no crontab yet is fine and is swallowed on the Pi. Not being able to ask is not: read as
  # an empty crontab, it would be written back as one.
  before="$(remote 'crontab -l 2>/dev/null || true')" ||
    die "Could not read the crontab on $PI_HOST, so it was left alone."

  crontab_file="$(mktemp)"
  { printf '%s' "$before" | grep -v -- "$mark\$" || true; } > "$crontab_file"
  [ -z "$line" ] || printf '%s\n' "$line" >> "$crontab_file"

  remote 'crontab -' < "$crontab_file"
  rm -f "$crontab_file"

  after="$(remote 'crontab -l 2>/dev/null' || true)"

  while IFS= read -r entry; do
    [ -n "$entry" ] || continue
    case "$entry" in *"$mark") continue ;; esac
    if ! printf '%s\n' "$after" | grep -qxF -- "$entry"; then
      survivors="$survivors  $entry"$'\n'
    fi
  done <<< "$before"

  if [ -n "$survivors" ]; then
    warn 'These lines were in the crontab before and are not in it now. Put them back:'
    printf '%s' "$survivors" >&2
    die 'Refusing to leave the crontab in this state quietly.'
  fi
}

# ------------------------------------------------------------------ the backup job

# The job itself is deploy/backup/backup.sh and runs on the Pi, from cron. Everything here is the
# remote control for it: what it is configured with, when it runs, and what it did last night.
#
# Its configuration is deliberately not in deploy/.env, which every other setting uses. Two reasons,
# both about the password: docker compose reads that file and interpolates what it finds, so a '$'
# in a password is either mangled or repeated back in a warning; and deploy/ is one of the three
# directories a deploy deletes before unpacking the new tree, so a credential kept there would have
# to be carried across a redeploy the way .env is. $PI_PATH/.backup is neither of those things.
BACKUP_STATE="$PI_PATH/.backup"
BACKUP_CONF="$BACKUP_STATE/backup.env"
BACKUP_JOB="$PI_PATH/deploy/backup/backup.sh"
BACKUP_LOG="$PI_PATH/backup.log"

# The crontab on this Pi is shared: SabaiThai's nightly backup is in it. Every line this script
# writes ends with this marker, and it is the only line this script will ever remove.
BACKUP_MARK='# multisudoku-backup'

# One key at a time, leaving the rest of the file alone — the password is set by a different command
# from the one that sets the hostname, and neither may forget what the other wrote. The value
# arrives on stdin and is never an argument: arguments are visible in 'ps' on a shared machine.
backup_set() {
  local name="$1"
  remote "umask 077 && mkdir -p '$BACKUP_STATE' && v=\$(cat) &&
          tmp=\$(mktemp '$BACKUP_CONF.XXXXXX') &&
          { grep -v '^$name=' '$BACKUP_CONF' 2>/dev/null || true; } > \"\$tmp\" &&
          printf '$name=%s\n' \"\$v\" >> \"\$tmp\" &&
          mv \"\$tmp\" '$BACKUP_CONF' && chmod 600 '$BACKUP_CONF'"
}

backup_get() { remote "sed -n 's/^$1=//p' '$BACKUP_CONF' 2>/dev/null | head -1" || true; }

# Written only when the key is not there at all, so that re-running backup-config to change the
# hostname cannot quietly reset a retention policy somebody tuned.
backup_default() {
  if ! remote "grep -q '^$1=' '$BACKUP_CONF' 2>/dev/null"; then
    printf '%s' "$2" | backup_set "$1"
  fi
}

backup_password() {
  local pass account
  account="$(backup_get BACKUP_FTP_USER)"

  # From the terminal rather than from stdin, and not echoed. The point of this command is that the
  # password is typed once, by a person, into something that does not keep it: not an argument, not
  # a shell history, not a file on this machine. Git Bash on Windows does not always give a readable
  # /dev/tty, so a plain read is the fallback — still unechoed, still never stored here.
  printf '    FTP password for %s (not echoed): ' "${account:-the backup account}"
  if [ -r /dev/tty ]; then
    read -rs pass < /dev/tty || die 'Could not read a password from the terminal.'
  else
    read -rs pass || die 'Could not read a password. Run this from an interactive shell.'
  fi
  printf '\n'

  [ -n "$pass" ] || die 'Nothing entered. The password on the Pi is unchanged.'
  printf '%s' "$pass" | backup_set BACKUP_FTP_PASSWORD
  detail "Written to $BACKUP_CONF on the Pi, readable only by $PI_USER."
}

backup_config() {
  local host='' user='' port='' rpath='' tls='' ask=no touched=no

  while [ $# -gt 0 ]; do
    case "$1" in
      --host)     shift; host="${1:-}" ;;
      --user)     shift; user="${1:-}" ;;
      --port)     shift; port="${1:-}" ;;
      --path)     shift; rpath="${1:-}" ;;
      --tls)      shift; tls="${1:-}" ;;
      --password) ask=yes ;;
      *) die "Unknown option for backup-config: $1" ;;
    esac
    shift
  done

  require_ssh
  step "Configuring the backup job on $PI_HOST"

  [ -n "$host" ]  && { printf '%s' "$host"  | backup_set BACKUP_FTP_HOST; touched=yes; }
  [ -n "$user" ]  && { printf '%s' "$user"  | backup_set BACKUP_FTP_USER; touched=yes; }
  [ -n "$port" ]  && { printf '%s' "$port"  | backup_set BACKUP_FTP_PORT; touched=yes; }
  [ -n "$rpath" ] && { printf '%s' "$rpath" | backup_set BACKUP_FTP_PATH; touched=yes; }
  [ -n "$tls" ]   && { printf '%s' "$tls"   | backup_set BACKUP_FTP_TLS;  touched=yes; }

  # A file with every key in it, so that what the job reads can be read by a person. See
  # deploy/backup/backup.env.example for what each of them is for.
  backup_default BACKUP_FTP_PORT      21
  backup_default BACKUP_FTP_PATH      ''
  backup_default BACKUP_FTP_TLS       require
  backup_default BACKUP_KEEP_DAYS     7
  backup_default BACKUP_KEEP_MONTHS   3
  backup_default BACKUP_CORPUS_DAY    7
  backup_default BACKUP_FTP_PASSWORD  ''

  [ "$ask" = yes ] && backup_password

  [ "$touched" = yes ] || [ "$ask" = yes ] ||
    detail 'Nothing given to change, so only the missing defaults were filled in.'

  step "What $PI_HOST will back up with"
  show_backup_config

  if [ -z "$(backup_get BACKUP_FTP_PASSWORD)" ]; then
    warn 'No password set, so the job cannot upload anything. Run: ./pi.sh backup-config --password'
  fi
}

# The password is not shown and not counted: on a screen somebody might be sharing, the length of a
# password is worth more to a stranger than it is to its owner.
show_backup_config() {
  local text name value
  text="$(remote "cat '$BACKUP_CONF' 2>/dev/null" || true)"

  [ -z "$text" ] && { detail "No configuration yet. Run ./pi.sh backup-config --host H --user U"; return 0; }

  while IFS= read -r line; do
    [ -n "$line" ] || continue
    name="${line%%=*}"
    value="${line#*=}"

    if [ "$name" = 'BACKUP_FTP_PASSWORD' ]; then
      [ -n "$value" ] && detail "$name  set" || detail "$name  (not set)"
    elif [ -z "$value" ]; then
      detail "$name  (not set)"
    else
      detail "$name=$value"
    fi
  done <<< "$text"
}

# Ship the two scripts on their own, without a deploy. A deploy ships them too — they are in the
# tree — but a deploy rebuilds the image and restarts the stack, which is a heavy price for fixing
# a line in a shell script, and 'run it and see' is how this job gets debugged.
push_backup_scripts() {
  remote "mkdir -p '$PI_PATH/deploy/backup'"
  scp -o BatchMode=yes -q "$ROOT/deploy/backup/backup.sh" "$ROOT/deploy/backup/prune.sh" \
    "$TARGET:$PI_PATH/deploy/backup/"
  remote "chmod +x '$PI_PATH/deploy/backup/backup.sh' '$PI_PATH/deploy/backup/prune.sh'"
}

backup_run() {
  require_ssh
  require_deployed

  remote "test -f '$BACKUP_CONF'" ||
    die "The backup job is not configured. Run: ./pi.sh install-backup-cron --host H --user U --password"

  # Shipped before every run, so what runs is what is in this working tree rather than whatever was
  # last deployed. The nightly cron run uses the Pi's copy of the same file.
  push_backup_scripts

  step "Running the backup on $PI_HOST"
  detail 'The API stops for the copy and starts again straight after; the slow parts come later.'
  remote "cd '$PI_PATH' && /usr/bin/bash '$BACKUP_JOB' $*"
}

# Everything needed to make the Pi back itself up, in one command: the scripts, the settings, the
# schedule. Re-run it to update any of the three — that is what makes it the command to reach for
# after changing the target, rather than something you run once and then have to remember the
# pieces of.
install_backup_cron() {
  local at='04:30' remove=no hour minute line
  local config_args=()

  while [ $# -gt 0 ]; do
    case "$1" in
      --at)     shift; at="${1:-}" ;;
      --remove) remove=yes ;;
      # Passed straight through, so this command can configure and schedule in one go.
      --host|--user|--port|--path|--tls) config_args+=("$1" "${2:-}"); shift ;;
      --password) config_args+=("$1") ;;
      *) die "Unknown option for install-backup-cron: $1" ;;
    esac
    shift
  done

  [[ "$at" =~ ^([01][0-9]|2[0-3]):([0-5][0-9])$ ]] ||
    die "--at wants a 24-hour HH:MM, got '$at'."
  hour="${at%%:*}"
  minute="${at##*:}"

  require_ssh
  require_deployed

  # The scripts and the settings first, the schedule last: a cron entry pointing at a job that is
  # not there, or is there but cannot log in, is a failure that arrives at 04:30 tomorrow instead
  # of now. '${a[@]+...}' is the empty-array-under-set-u dance.
  if [ "$remove" = no ]; then
    step "Shipping the backup job to $PI_HOST"
    push_backup_scripts
    detail 'deploy/backup/backup.sh and prune.sh'
    backup_config ${config_args[@]+"${config_args[@]}"}
  fi

  # 03:30 is SabaiThai's backup. Two jobs pushing to the same FTP host at the same minute would work
  # and would still be worth avoiding: they share this machine's uplink and its cores.
  if [ "$remove" = no ] && [ "$at" = '03:30' ]; then
    warn 'SabaiThai backs up at 03:30 on this Pi. Pick another minute unless you mean to overlap.'
  fi

  line="$minute $hour * * * cd '$PI_PATH' && /usr/bin/bash deploy/backup/backup.sh >> '$BACKUP_LOG' 2>&1 $BACKUP_MARK"

  if [ "$remove" = yes ]; then
    step "Removing the backup job's cron entry on $PI_HOST"
    set_cron_line "$BACKUP_MARK" ''
  else
    step "Scheduling the backup on $PI_HOST for $at every night"
    set_cron_line "$BACKUP_MARK" "$line"
  fi

  if [ "$remove" = yes ]; then
    detail 'Gone. Nothing else in the crontab was touched, and nothing already uploaded was deleted.'
    return 0
  fi

  detail "$line"
  detail "Output appends to $BACKUP_LOG. Everything else in the crontab is untouched."
  detail 'Nightly: the user store. Sundays: the corpus as well.'
  detail 'Verify it now with ./pi.sh backup, and check on it later with ./pi.sh backup-status.'
}

backup_status() {
  local line

  require_ssh
  step "The backup job on $PI_HOST"

  line="$(remote "crontab -l 2>/dev/null | grep -- '$BACKUP_MARK\$'" || true)"
  if [ -n "$line" ]; then
    detail "Scheduled  $line"
  else
    warn 'No cron entry, so nothing runs on its own. Run: ./pi.sh install-backup-cron'
  fi

  if ! remote "test -f '$BACKUP_CONF'"; then
    warn 'Not configured. Run: ./pi.sh backup-config --host H --user U --password'
    return 0
  fi

  show_backup_config

  step 'What the job says'
  remote "cd '$PI_PATH' && /usr/bin/bash '$BACKUP_JOB' --status" ||
    warn 'The job could not reach the FTP target. The credentials or the account are the first thing to check.'

  # A backup job that quietly stopped working looks exactly like one that is working, right up to
  # the evening it is needed. This is the cheapest possible version of noticing.
  if remote "find '$BACKUP_STATE/last-run' -mtime +1 2>/dev/null | grep -q ."; then
    warn 'The last run is more than a day old, and this is supposed to be nightly.'
  fi

  step 'The end of the log'
  remote "tail -n 12 '$BACKUP_LOG' 2>/dev/null" ||
    detail 'No log yet. Cron writes it; ./pi.sh backup runs the same job by hand.'
}

# ------------------------------------------------------------------ the monthly mail

# Brevo deactivates an API key after 90 days without a successful call, and deletes a free account
# after four months without use. Sessions here last a year, so a household that is signed in sends
# nothing for longer than either. One real message a month keeps both alive, and is a test of the
# whole path as well: the month it does not arrive is the month to run ./pi.sh cli mail-test.
MAIL_LOG="$PI_PATH/mail.log"
MAIL_MARK='# multisudoku-mail'

install_mail_cron() {
  local to='' remove=no line

  while [ $# -gt 0 ]; do
    case "$1" in
      --to)     shift; to="${1:-}" ;;
      --remove) remove=yes ;;
      *) die "Unknown option for install-mail-cron: $1" ;;
    esac
    [ $# -eq 0 ] || shift
  done

  # Narrow on purpose: the address goes into a shell command, and cron reads a '%' as a line break.
  if [ "$remove" = no ] && ! [[ "$to" =~ ^[A-Za-z0-9._+-]+@[A-Za-z0-9.-]+$ ]]; then
    die "Who should the monthly message go to? Usage: ./pi.sh install-mail-cron --to you@example.com"
  fi

  require_ssh
  require_deployed

  if [ "$remove" = yes ]; then
    step "Removing the monthly mail's cron entry on $PI_HOST"
    set_cron_line "$MAIL_MARK" ''
    detail 'Gone. Nothing else in the crontab was touched.'
    return 0
  fi

  # Nine in the morning, well clear of the backup, which stops the api this runs inside.
  line="0 9 1 * * { date; $COMPOSE exec -T api dotnet /app/cli/multisudoku.dll mail-test $to; } >> '$MAIL_LOG' 2>&1 $MAIL_MARK"

  step "Scheduling a message on $PI_HOST for 09:00 on the 1st of every month"
  set_cron_line "$MAIL_MARK" "$line"
  detail "$line"
  detail "Output appends to $MAIL_LOG. Everything else in the crontab is untouched."
  detail "The first one is next month's. Send one now with ./pi.sh cli mail-test $to"
}

# ------------------------------------------------------------------ deployment

warn_exposure() {
  [ "$PI_BIND" = '127.0.0.1' ] && return 0

  warn "Published on $PI_BIND:$PI_PORT as well as through the tunnel."
  warn 'The API authenticates now, so this is no longer dangerous the way it was — but the edge'
  warn 'rate limit and the Access application are only in force for requests that arrive through'
  warn 'Cloudflare, and this is a way in that does not. PI_BIND=127.0.0.1 is the default and closes'
  warn 'it; the UIs no longer need it, because the host serves them itself.'
}

# ------------------------------------------------------------------ the deployment's configuration

# What the deployment has to know that the image cannot: who Cloudflare says an administrator is,
# what hostname the builder answers on, and how to send a one-time code. None of it is in git — two
# of them are secrets and all of them are facts about one installation — so it lives in .env on the
# Pi, and a deploy merges rather than rewrites.
#
# Merging is the whole point. Rewriting the file, which is what this used to do, means every routine
# redeploy silently turns the admin surface off and stops the mail, and the symptom arrives days
# later as "the account screen says 503". Set them in this shell to change them; leave them unset to
# keep what is already there.
ENV_KEPT=(
  MULTISUDOKU_TUNNEL_TOKEN
  MULTISUDOKU_ACCESS_TEAM
  MULTISUDOKU_ACCESS_AUDIENCE
  MULTISUDOKU_ACCESS_SERVICE_TOKEN
  MULTISUDOKU_BUILDER_HOST
  MULTISUDOKU_MAIL_KEY
  MULTISUDOKU_MAIL_FROM
)

# Whether this deployment runs the tunnel. A compose profile rather than a service that is always
# there, because cloudflared with no token is a container that restarts forever — and an
# installation being set up, or one deliberately kept to the LAN, has no token.
#
# Read from the Pi once per command rather than per compose call: the answer is over there, and
# every verb below drives compose several times.
PROFILES=''

load_profiles() {
  [ -n "$(env_field MULTISUDOKU_TUNNEL_TOKEN "$(remote_env)")" ] && PROFILES='--profile tunnel'
  return 0
}

remote_env() { remote "cat '$PI_PATH/deploy/.env' 2>/dev/null" || true; }

# The value of one key in an .env file held in a string.
env_field() { printf '%s\n' "$2" | sed -n "s/^$1=//p" | head -1; }

write_env() {
  local existing name value
  existing="$(remote_env)"

  {
    # These three describe this deploy and are always taken from it.
    printf 'MULTISUDOKU_BIND=%s\n' "$PI_BIND"
    printf 'MULTISUDOKU_PORT=%s\n' "$PI_PORT"
    printf 'MULTISUDOKU_IMPORT_WHEN_EMPTY=true\n'

    for name in "${ENV_KEPT[@]}"; do
      value="$(printenv "$name" || true)"
      [ -z "$value" ] && value="$(env_field "$name" "$existing")"
      printf '%s=%s\n' "$name" "$value"
    done
  } | remote "cat > '$PI_PATH/deploy/.env'"
}

# Each of these fails quietly and differently: no Access is an admin surface that refuses everybody,
# no builder hostname is a builder nobody is ever served, and no mail key is a sign-in page that
# sends nothing. Said out loud at the end of a deploy rather than discovered later.
warn_configuration() {
  local env_text missing=()
  env_text="$(remote_env)"

  [ -z "$(env_field MULTISUDOKU_TUNNEL_TOKEN "$env_text")" ] && missing+=('the tunnel token')
  [ -z "$(env_field MULTISUDOKU_ACCESS_TEAM "$env_text")" ] && missing+=('Auth:Access:Team')
  [ -z "$(env_field MULTISUDOKU_ACCESS_AUDIENCE "$env_text")" ] && missing+=('Auth:Access:Audience')
  [ -z "$(env_field MULTISUDOKU_BUILDER_HOST "$env_text")" ] && missing+=('Ui:BuilderHost')
  [ -z "$(env_field MULTISUDOKU_MAIL_KEY "$env_text")" ] && missing+=('Mail:ApiKey')

  [ ${#missing[@]} -eq 0 ] && return 0

  warn "Not configured on $PI_HOST: ${missing[*]}"
  warn 'Set the matching MULTISUDOKU_* variable in this shell and deploy again, or write it into'
  warn "$PI_PATH/deploy/.env by hand. ./pi.sh env shows what is there; deploy/README.md says where"
  warn 'each value comes from.'
}

# What the deployment is configured with, with the one secret among them masked. The first thing to
# look at when the builder cannot administer anything or a code never arrives.
show_env() {
  local env_text name value
  env_text="$(remote_env)"

  [ -z "$env_text" ] && { detail 'No .env on the Pi yet. Run ./pi.sh deploy.'; return 0; }

  while IFS= read -r line; do
    name="${line%%=*}"
    value="${line#*=}"

    if [ -z "$value" ]; then
      detail "$name  (not set)"
    elif [ "$name" = 'MULTISUDOKU_MAIL_KEY' ] || [ "$name" = 'MULTISUDOKU_TUNNEL_TOKEN' ]; then
      detail "$name  set, ${#value} characters"
    else
      detail "$name=$value"
    fi
  done <<< "$env_text"
}

# The player's solver, compiled to WebAssembly ahead of time, into ui/apps/ui-app/public/engine.
#
# Built here and shipped, never on the Pi: the ahead-of-time compile needs the wasm-tools workload
# and minutes of every core, and the Pi is shared. The image's node stage copies public/ into the
# app like any other static file, so nothing in the Dockerfile knows about it.
#
# It is built from the working tree, so the sources it is built from must be the committed ones -
# the rest of a deploy is HEAD, and a solver from uncommitted code would answer differently from
# the server shipped beside it. build-engine.ps1 skips the compile when the sources have not moved
# since the last ahead-of-time build.
build_engine() {
  local dirty
  dirty="$(git status --porcelain -- src/Core src/Engine src/Wasm Directory.Build.props)"
  [ -z "$dirty" ] || die "The solver's sources have uncommitted changes, and the solver is built from the
    working tree while the rest of a deploy is HEAD. Commit them, or deploy with --no-engine:
$dirty"

  local shell
  if command -v powershell.exe >/dev/null 2>&1; then shell=powershell.exe
  elif command -v pwsh >/dev/null 2>&1; then shell=pwsh
  else die 'Building the solver needs PowerShell. Deploy with --no-engine to ship without it.'
  fi

  "$shell" -NoProfile -ExecutionPolicy Bypass -File "$ROOT/scripts/build-engine.ps1" -Aot \
    || die 'The solver did not build. Deploy with --no-engine to ship without it; the player then asks the server.'
}

deploy() {
  local build=yes
  local dry=no
  local engine=yes

  while [ $# -gt 0 ]; do
    case "$1" in
      --no-build) build=no ;;
      --no-engine) engine=no ;;
      --dry-run)  dry=yes ;;
      --bind) shift; PI_BIND="${1:-}" ;;
      --port) shift; PI_PORT="${1:-}" ;;
      *) die "Unknown option for deploy: $1" ;;
    esac
    shift
  done

  step "Checking $TARGET"
  require_ssh
  require_docker
  detail "$(remote 'uname -m; docker --version' | tr '\n' ' ')"
  require_ours
  require_free_port
  require_space 6144
  show_neighbours

  if [ -n "$(git status --porcelain)" ]; then
    warn 'The working tree has uncommitted changes. Only committed files are deployed.'
  fi

  local revision archive
  revision="$(git rev-parse --short HEAD)"
  detail "Deploying $revision to $TARGET:$PI_PATH, port $PI_PORT bound to $PI_BIND"

  if [ "$dry" = yes ]; then
    step 'Dry run; nothing was changed'
    warn_exposure
    return 0
  fi

  if [ "$engine" = yes ]; then
    step "Building the player's solver"
    build_engine
  fi

  step 'Packing the committed tree'
  archive="$(mktemp -t multisudoku-XXXXXX.tar)"
  git archive --format=tar -o "$archive" HEAD

  # build output, and git-ignored, so git archive leaves it out; appended under the path the image
  # expects it at
  if [ "$engine" = yes ]; then
    tar -rf "$archive" -C "$ROOT" ui/apps/ui-app/public/engine
    detail "with the solver ($(cat "$ROOT/ui/apps/ui-app/public/engine/source.txt"))"
  else
    warn 'Shipping without the solver: the player will ask the server for every hint and answer.'
  fi
  detail "$(human_size "$(size_of "$archive")")"

  # /opt is root-owned, so the directory is made once with sudo and then belongs to the deploying
  # user. Nothing after this needs elevation.
  step "Provisioning $PI_PATH"
  remote "sudo mkdir -p '$PI_PATH' && sudo chown $PI_USER:$PI_USER '$PI_PATH' && mkdir -p '$STAGE'"

  step "Copying to $TARGET"
  scp -o BatchMode=yes -q "$archive" "$TARGET:/tmp/multisudoku-deploy.tar"
  rm -f "$archive"

  # The tree is replaced rather than merged, so a file deleted in git goes away on the Pi too. The
  # data volume is not in here and is not touched.
  #
  # What is removed is every top-level entry the archive is about to write, asked of git rather than
  # written out here. The hand-written list said src, deploy and Resources, and went on saying it
  # after ui/ joined the tree — so tar unpacked the new UI over the old one and a file deleted in
  # git stayed. That is invisible until a rename: Weekly.tsx became Series.tsx, the ghost was still
  # in ui/apps/ui-app/src, and tsc type-checked it against types that had moved on. The deploy died
  # inside the image build, on a file that is not in the repository.
  #
  # Nothing outside that list is touched, which is what keeps .staging, .backup and backup.log — the
  # deployment's own state, none of it in git — across a deploy.
  #
  # .env is the one exception, and it has to be carried by hand: it lives in deploy/, it is not in
  # git, and it holds the only copy of the tunnel token and of which Access application guards this
  # installation. Deleting it and writing it again from what this shell happens to know is how a
  # routine redeploy silently turns the deployment off — which is exactly what happened the first
  # time this ran, because write_env reads the old file and the old file had already been removed.
  #
  # Carried through $PI_PATH rather than through a variable in this script: $PI_PATH is not one of
  # the directories being removed, so a deploy that dies between the two halves still leaves the
  # file somewhere the next one can find it.
  local unpack stale=''
  while IFS= read -r entry; do
    [ -n "$entry" ] || continue
    stale="$stale '$PI_PATH/$entry'"
  done <<< "$(git ls-tree --name-only HEAD)"

  unpack="cp -f '$PI_PATH/deploy/.env' '$PI_PATH/.env.carried' 2>/dev/null || true"
  unpack="$unpack; rm -rf$stale"
  unpack="$unpack && tar -xf /tmp/multisudoku-deploy.tar -C '$PI_PATH' && rm /tmp/multisudoku-deploy.tar"
  unpack="$unpack && { mv -f '$PI_PATH/.env.carried' '$PI_PATH/deploy/.env' 2>/dev/null || true; }"

  remote "$unpack"

  step 'Writing .env'
  detail 'Access, the builder hostname and the mail key are kept from the previous deploy unless'
  detail 'this shell has a value of its own for them. See write_env.'
  write_env

  if [ "$build" = yes ]; then
    step 'Building the image on the Pi (a few minutes)'
    detail 'This is the one part that leans on the machine; the SDK build is held to two MSBuild'
    detail 'workers, but pick a moment when the neighbours are not busy. --no-build skips it.'
    compose build
  fi

  step 'Starting'
  load_profiles
  [ -n "$PROFILES" ] || detail 'No tunnel token, so the tunnel is not part of this deployment.'
  compose 'up -d'

  step 'Waiting for the health check'
  wait_healthy || die 'Deployed, but the service is not healthy.'

  if [ "$build" = yes ]; then
    # Every build on the Pi leaves its layers in BuildKit's cache, and nothing else ever clears
    # it: 36 GB had piled up by 2026-11. Keep a week's worth so a quick redeploy stays fast, and
    # drop the image the new one replaced (dangling = untagged and in no container, so nothing
    # a neighbour is running).
    step 'Pruning the build cache'
    remote "docker builder prune -f --filter until=168h | tail -1; docker image prune -f | tail -1"
  fi

  step "Deployed $revision"
  show_store
  detail "http://127.0.0.1:$PI_PORT/api/health on the Pi, and whatever cloudflared maps to it"
  detail 'Both UIs are served by this host now: the player app on every hostname, the builder on'
  detail 'the one named by Ui:BuilderHost. run_builder_local.ps1 is for working on the backend.'
  warn_exposure
  warn_configuration
}

# ------------------------------------------------------------------ entry point

usage() {
  cat <<USAGE
Usage: ./pi.sh <command> [options]

Deployment
  deploy [--bind ADDR] [--port N] [--no-build] [--no-engine] [--dry-run]
                      Ship the committed tree, build the image on the Pi and start it. Provisions
                      the directory on first run, and the container then creates the database:
                      migrations, catalogue seed, and the bundled corpora when the store is empty.
                      The player's solver is compiled to WebAssembly here first (several minutes,
                      only when its sources changed; needs the wasm-tools workload) and shipped
                      with the tree. --no-engine ships without it, and the player then asks the
                      server for every solve. --dry-run runs every check and changes nothing.
  up | down | restart Start or stop the stack without redeploying. 'down' keeps the store.
  status              Health, container state, and what the store holds.
  logs [lines]        Tail the API log, 100 lines by default.
  env                 What the deployment is configured with: the Cloudflare Access application, the
                      builder's hostname and whether a mail key is set. The first place to look when
                      the builder cannot administer anything, or a one-time code never arrives.

                      These are merged on deploy rather than rewritten, so they survive a redeploy.
                      To change one, set it in this shell and deploy again:
                      MULTISUDOKU_ACCESS_TEAM, MULTISUDOKU_ACCESS_AUDIENCE, MULTISUDOKU_BUILDER_HOST,
                      MULTISUDOKU_MAIL_KEY, MULTISUDOKU_MAIL_FROM. See deploy/README.md.

The database
  The store is two files: the corpus, which is authored here and shipped up, and the user store,
  which is made on the Pi and only ever read here.

  push-db [file]      Upload a local corpus, replacing the one on the Pi. This is how the 3.1M-puzzle
                      corpus gets there: import and rate it here, then push it up. The Pi's players
                      and their results are in the other file and are not touched.
  pull-db [file]      Download the Pi's corpus to work on it here. The offsite backup is a separate
                      thing that runs on the Pi; see below.
  pull-db-user [file] Download the Pi's user store — who plays there and what they have solved — to
                      read or debug against locally. One direction only: nothing pushes one up.

  All three default to the file this machine runs on: \$MULTISUDOKU_DB or \$MULTISUDOKU_USER_DB when
  set, otherwise the one in data/ at the repository root, which is where the API and CLI look. The two pulls
  refuse to write one while the api host here is up on port $LOCAL_API_PORT, because SQLite holds the
  file open and that host would go on serving what it had already read. Stop it with ./stop_local.ps1,
  or name a file to write elsewhere. The push refuses too, because that host keeps its latest writes
  in the -wal beside the file, and folds a -wal a killed host left behind into the file before it
  sends it. Today:
                      corpus $(local_db 2>/dev/null || echo '(none yet: build and import first)')
                      user   $(local_user_db_target)

  restore-db <file> [--user | --corpus]
                      Put a backup back. Takes what the nightly job writes — a gzipped copy of
                      either store — and works out from the name which one it is. Asks before it
                      overwrites, because restoring the user store cannot be undone.

Offsite backup
  The Pi copies itself out to an FTP target over TLS, by cron, without anybody being there. The
  user store goes nightly because it is kilobytes and cannot be made again; the corpus goes weekly
  because it is 1.6 GB and can be, expensively. Retention on the remote is the last 7 days plus the
  newest of each of the last 3 months, for both. deploy/backup/ holds the job and the pruning.

  install-backup-cron Put the scripts and the FTP settings on the Pi and schedule it nightly.
      [--at HH:MM] [--host H] [--user U] [--port N] [--path P] [--tls require|off]
      [--password] [--remove]
                      Re-run it to update any of the three. 04:30 by default. --password prompts
                      without echoing and is the only way to set one, so it is never an argument in
                      a shell history or in 'ps'. The crontab is shared with SabaiThai, so this only
                      ever touches its own line and proves the others survived.
  backup [--dry-run | --corpus | --user-only]
                      Run it now, after re-shipping the scripts. --dry-run checks the account can
                      log in and ships nothing; --corpus forces the weekly half on a night that is
                      not its night.
  backup-config       The settings on their own, without touching the schedule. Same options as
                      install-backup-cron. They live in $PI_PATH/.backup/backup.env on the Pi,
                      which is outside what a deploy replaces and is not read by docker compose.
  backup-status       Whether it is scheduled, what it is configured with, what the last run did,
                      what is actually on the remote, and the end of the log.

Sign-in mail
  install-mail-cron --to ADDRESS | --remove
                      Send a test message on the 1st of every month. Brevo deactivates a key nobody
                      has used for 90 days, and people who stay signed in never need a code. Only
                      ever touches its own line in the crontab.

Work on the Pi
  rate [args]         Run the rating pass in the container, e.g. rate --limit 500. It uses every
                      core of the Pi unless told otherwise.
  cli [args]          Run any multisudoku command in the container.
  ssh | shell         An interactive shell on the Pi, in the deployment directory.

Sharing the machine
  neighbours          What else runs on the Pi, and what this deployment uses that it does not:
                      one port, one compose project, one network, one volume, one directory.

Environment
  PI_HOST=$PI_HOST PI_USER=$PI_USER PI_PATH=$PI_PATH PI_PORT=$PI_PORT PI_BIND=$PI_BIND
USAGE
}

command="${1:-}"
[ $# -gt 0 ] && shift || true

case "$command" in
  deploy)
    deploy "$@"
    ;;
  up)
    require_ssh; require_deployed; load_profiles
    compose 'up -d'
    wait_healthy && show_store
    ;;
  down)
    require_ssh; require_deployed; load_profiles
    step 'Stopping the stack; the store is kept'
    compose down
    ;;
  restart)
    require_ssh; require_deployed; load_profiles
    compose 'restart api'
    wait_healthy && show_store
    ;;
  status)
    require_ssh; require_deployed; load_profiles
    step "$TARGET"
    compose ps
    show_store
    ;;
  neighbours)
    neighbours
    ;;
  env)
    require_ssh
    step "How $PI_HOST is configured"
    show_env
    ;;
  logs)
    require_ssh; require_deployed
    compose "logs --tail ${1:-100} api"
    ;;
  push-db)
    push_db "$@"
    ;;
  pull-db)
    pull_db "$@"
    ;;
  pull-db-user)
    pull_db_user "$@"
    ;;
  restore-db)
    restore_db "$@"
    ;;
  backup)
    backup_run "$@"
    ;;
  backup-config)
    backup_config "$@"
    ;;
  install-backup-cron)
    install_backup_cron "$@"
    ;;
  backup-status)
    backup_status
    ;;
  install-mail-cron)
    install_mail_cron "$@"
    ;;
  rate)
    require_ssh; require_deployed
    compose "exec -T api dotnet /app/cli/multisudoku.dll rate ${*:---limit 100}"
    ;;
  cli)
    require_ssh; require_deployed
    compose "exec -T api dotnet /app/cli/multisudoku.dll $*"
    ;;
  ssh | shell)
    ssh -t "$TARGET" "cd '$PI_PATH' && exec bash -l"
    ;;
  '' | -h | --help | help)
    usage
    ;;
  *)
    usage
    die "Unknown command: $command"
    ;;
esac
