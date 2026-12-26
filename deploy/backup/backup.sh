#!/usr/bin/env bash
#
# Offsite backup of the store, run on the Pi by cron.
#
# What is irreplaceable here is small, and what is large is reproducible, so the two halves of the
# store go up on different schedules. The user store — who plays here and what they have solved —
# goes every night and is a few kilobytes. The corpus goes once a week, because 1.6 GB of rated
# puzzles can be rebuilt from 'multisudoku import' and 'multisudoku rate' but only by spending days
# of this machine's cores on it: worth carrying offsite, not worth carrying nightly.
#
# Transport is FTP over explicit TLS (AUTH TLS, port 21) against a Hostpoint account dedicated to
# this project, which is the arrangement SabaiThai already uses on this machine. The password never
# reaches the process list: curl reads it from a config file handed to it on stdin.
#
# This is the only part of the deployment that runs unattended, so it is written to fail safely and
# visibly. The API is started again even when a copy dies half way through; nothing on the remote is
# deleted until the new upload has been verified byte for byte; and every run leaves its verdict in
# .backup/last-run, which is what './pi.sh backup-status' reads.
#
# Usage:  deploy/backup/backup.sh [--corpus | --user-only] [--dry-run] [--status]
# Cron:   30 4 * * * cd /opt/multisudoku && /usr/bin/bash deploy/backup/backup.sh >> backup.log 2>&1
#         installed by './pi.sh install-backup-cron'.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"

# Everything this job owns lives outside the directories a deploy replaces — 'pi.sh deploy' removes
# src/, deploy/ and Resources/ before unpacking the new tree, so a config file under deploy/ would
# be a password that evaporates on the next redeploy.
STATE="$ROOT/.backup"
CONF="$STATE/backup.env"
STAGING="$STATE/staging"
STATUS="$STATE/last-run"

VOLUME='multisudoku_data'
IMAGE='multisudoku-api:latest'
CORPUS_DB='/data/multisudoku.db'
USER_DB='/data/multisudoku.user.db'
STAMP="$(date +%F_%H%M%S)"

USER_PREFIX='multisudoku-user-'
CORPUS_PREFIX='multisudoku-corpus-'

log()  { printf '%s  %s\n' "$(date +'%F %T')" "$*"; }
warn() { log "WARNING: $*"; }

# A failed run says why in one place a human will actually look. Written on the way out of the
# failing step rather than by a trap, so the reason recorded is the one that mattered rather than
# whatever happened to fail last during the unwinding.
fail() {
    log "ERROR: $*"
    printf 'failed  %s  %s\n' "$(date +'%F %T')" "$*" > "$STATUS" 2>/dev/null || true
    exit 1
}

compose() { docker compose -f "$ROOT/deploy/docker-compose.yml" "$@"; }

# ------------------------------------------------------------------ arguments

WANT_CORPUS=auto
DRY_RUN=0
STATUS_ONLY=0

while [ $# -gt 0 ]; do
    case "$1" in
        --corpus)    WANT_CORPUS=yes ;;
        --user-only) WANT_CORPUS=no ;;
        --dry-run)   DRY_RUN=1 ;;
        --status)    STATUS_ONLY=1 ;;
        *) fail "unknown option: $1" ;;
    esac
    shift
done

# ------------------------------------------------------------------ configuration

# Never 'source' this file: a password is arbitrary text, and sourcing it runs whatever it happens
# to contain. One key at a time instead, the way the neighbouring project reads its own. The
# '|| true' is for the optional keys — pipefail would otherwise turn a missing one into a failed
# backup.
conf_get() { grep -m1 "^$1=" "$CONF" 2>/dev/null | cut -d= -f2- | tr -d '\r' || true; }

[ -f "$CONF" ] || fail "not configured: $CONF does not exist. Run ./pi.sh backup-config"

HOST="$(conf_get BACKUP_FTP_HOST)"
PORT="$(conf_get BACKUP_FTP_PORT)";           PORT="${PORT:-21}"
USER="$(conf_get BACKUP_FTP_USER)"
PASS="$(conf_get BACKUP_FTP_PASSWORD)"
RPATH="$(conf_get BACKUP_FTP_PATH)"
TLS="$(conf_get BACKUP_FTP_TLS)";             TLS="${TLS:-require}"
KEEP_DAYS="$(conf_get BACKUP_KEEP_DAYS)";     KEEP_DAYS="${KEEP_DAYS:-7}"
KEEP_MONTHS="$(conf_get BACKUP_KEEP_MONTHS)"; KEEP_MONTHS="${KEEP_MONTHS:-3}"
CORPUS_DAY="$(conf_get BACKUP_CORPUS_DAY)";   CORPUS_DAY="${CORPUS_DAY:-7}"

[ -n "$HOST" ] && [ -n "$USER" ] || fail "BACKUP_FTP_HOST / BACKUP_FTP_USER missing in $CONF"
[ -n "$PASS" ] || fail "BACKUP_FTP_PASSWORD is empty in $CONF. Run ./pi.sh backup-config --password"

# The path is relative to whatever the FTP account logs into; empty means the login directory
# itself, which is the normal case for an account scoped to one project's backup folder.
RPATH="${RPATH#/}"; RPATH="${RPATH%/}"
URL="ftp://$HOST:$PORT/${RPATH:+$RPATH/}"

# Explicit TLS is required by default: without it the password and the whole user store cross the
# internet in clear. Downgrading is possible and is meant to be a deliberate, visible act.
TLS_OPTS=(--ssl-reqd)
if [ "$TLS" = 'off' ]; then
    TLS_OPTS=()
    warn 'BACKUP_FTP_TLS=off — this run uploads over cleartext FTP'
fi

# A quoted value in a curl config file is C-escaped: curl turns '\\' back into a backslash and '\"'
# into a quote when it reads one. So a password containing either has to be written the way curl
# reads it, or curl authenticates with something other than what is stored — and the server answers
# 530, which looks exactly like a wrong password, because by then it is one. Worth the two lines:
# this failed against a real password the first time it ran.
curl_escape() { printf '%s' "$1" | sed 's/[\\"]/\\&/g'; }

# -K - reads the credentials from stdin, which keeps them out of 'ps' and stops the '@' in the
# account name being read as the start of a hostname. The retries are for a flaky uplink, not for a
# wrong password: curl does not retry an authentication failure.
curl_ftp() {
    printf 'user = "%s:%s"\n' "$(curl_escape "$USER")" "$(curl_escape "$PASS")" |
        curl -sS -K - --connect-timeout 20 "${TLS_OPTS[@]}" \
             --retry 2 --retry-delay 10 --retry-all-errors "$@"
}

# What this run would be called. Computed here because both the dry run and the real one say it.
USER_FILE="$USER_PREFIX$STAMP.db.gz"
CORPUS_FILE="$CORPUS_PREFIX$STAMP.db.gz"

corpus_suffix() { [ "$WANT_CORPUS" = yes ] && printf ' + %s' "$CORPUS_FILE"; return 0; }

# ------------------------------------------------------------------ status

if [ "$STATUS_ONLY" = 1 ]; then
    printf 'Target    %s\n' "$URL"
    printf 'Account   %s\n' "$USER"
    printf 'Last run  %s' "$(cat "$STATUS" 2>/dev/null || printf 'never\n')"
    printf '\nOn the remote\n'
    curl_ftp "$URL" || fail "cannot list $URL"
    exit 0
fi

# ------------------------------------------------------------------ what this run ships

# Day 7 is Sunday. A weekly corpus rather than a nightly one is the whole point of the schedule, so
# turning it off has to be spelled out rather than arrived at by leaving something blank.
if [ "$WANT_CORPUS" = auto ]; then
    if [ "$CORPUS_DAY" = 'off' ] || [ "$(date +%u)" != "$CORPUS_DAY" ]; then
        WANT_CORPUS=no
    else
        WANT_CORPUS=yes
    fi
fi

mkdir -p "$STAGING"

if [ "$DRY_RUN" = 1 ]; then
    log 'dry run: nothing is copied, uploaded or deleted'
    log "would ship $USER_FILE$(corpus_suffix) to $URL"
    log 'checking that the account can log in and list'
    curl_ftp "$URL" >/dev/null || fail "cannot log in to $URL as $USER"
    log "the account works — retention: the last $KEEP_DAYS days + the newest of $KEEP_MONTHS months"
    bash "$ROOT/deploy/backup/prune.sh" --dry-run
    exit 0
fi

# ------------------------------------------------------------------ taking the copy

# A SQLite file copied out from under a running writer can hold half a transaction, so the API comes
# down for the copy. Measured on this Pi: about 6 seconds on a nightly run, about 32 on a corpus
# night, nearly all of it the 1.6 GB copy itself. The slow parts — compressing, which is 78 seconds
# for the corpus, and uploading — deliberately happen afterwards with the API back up, which is why
# a corpus run costs two minutes and thirty-two seconds of downtime rather than two minutes of it.
# This is what pull-db and pull-db-user do by hand, for the same reason; see AGENTS.md.
API_WAS_RUNNING=no

restore_api() {
    if [ "$API_WAS_RUNNING" = yes ]; then
        API_WAS_RUNNING=no
        compose start api >/dev/null 2>&1 || warn 'could not start the api again — check ./pi.sh status'
        log 'the api is back up'
    fi
}

# An unattended job must not be able to leave the service down. Whatever happens below — a failed
# copy, a full disk, a kill — the API is started again on the way out.
trap restore_api EXIT

store_has() {
    docker run --rm -v "$VOLUME":/data --entrypoint sh "$IMAGE" -c "test -f $1"
}

# Out through a throwaway container rather than off the host filesystem: the volume is root-owned
# and nothing here is allowed to use sudo. As the image's own user, because the files belong to it
# and this needs no more than that.
copy_out() {
    docker run --rm -v "$VOLUME":/data --entrypoint sh "$IMAGE" -c "cat $1" > "$2"
}

store_has "$USER_DB" || fail "no user store in $VOLUME yet — the api host makes one on its first start"

if [ "$WANT_CORPUS" = yes ]; then
    # Two copies of the corpus land here before the first is deleted: the raw file and its gzip.
    # Refusing on a nearly full disk matters more than usual on a machine whose disk is shared with
    # a neighbour's postgres.
    free_mb="$(df -Pm "$STATE" | awk 'NR==2 {print $4}')"
    if [ -n "$free_mb" ] && [ "$free_mb" -lt 6144 ]; then
        warn "only ${free_mb} MB free — skipping the corpus this run; the user store still goes"
        WANT_CORPUS=no
    fi
fi

if [ -n "$(compose ps --status running -q api 2>/dev/null)" ]; then
    API_WAS_RUNNING=yes
    log 'stopping the api for the copy'
    compose stop api >/dev/null
else
    log 'the api is not running; copying the store as it lies'
fi

# One clean open and close of the stopped store checkpoints its write-ahead log into the database
# file, so what gets copied is the whole store rather than a main file plus a log nobody brought
# along. 'db' is the cheapest command that opens both of them.
log 'checkpointing the write-ahead logs'
compose run --rm -T --entrypoint dotnet api /app/cli/multisudoku.dll db >/dev/null 2>&1 ||
    warn 'the checkpoint failed; this copy may lag the newest writes by a transaction'

log 'copying the user store out of the volume'
copy_out "$USER_DB" "$STAGING/user.raw" || fail 'could not copy the user store out of the volume'
[ -s "$STAGING/user.raw" ] || fail 'the user store copied out empty'

if [ "$WANT_CORPUS" = yes ]; then
    if store_has "$CORPUS_DB"; then
        log 'copying the corpus out of the volume (it is 1.6 GB)'
        copy_out "$CORPUS_DB" "$STAGING/corpus.raw" || fail 'could not copy the corpus out of the volume'
        [ -s "$STAGING/corpus.raw" ] || fail 'the corpus copied out empty'
    else
        warn 'no corpus in the volume — shipping the user store only'
        WANT_CORPUS=no
    fi
fi

restore_api
trap - EXIT

# ------------------------------------------------------------------ compress

# A SQLite file opens with a fixed header string. A truncated or half-written copy does not have
# it, and finding that out here is far better than finding it out on the evening the copy is
# needed. The same check pi.sh makes on a pulled database, for the same reason.
assert_sqlite() {
    [ "$(head -c 15 "$1")" = 'SQLite format 3' ] || fail "$1 does not look like a SQLite database"
}

assert_sqlite "$STAGING/user.raw"
gzip -c "$STAGING/user.raw" > "$STAGING/$USER_FILE"
rm -f "$STAGING/user.raw"
log "compressed $USER_FILE ($(stat -c %s "$STAGING/$USER_FILE") bytes)"

if [ "$WANT_CORPUS" = yes ]; then
    assert_sqlite "$STAGING/corpus.raw"
    log 'compressing the corpus (a minute or two)'
    gzip -c "$STAGING/corpus.raw" > "$STAGING/$CORPUS_FILE"
    rm -f "$STAGING/corpus.raw"
    log "compressed $CORPUS_FILE ($(stat -c %s "$STAGING/$CORPUS_FILE") bytes)"
fi

# ------------------------------------------------------------------ upload

# curl reporting success means the transfer ended without an error, not that the bytes are all
# there. Asking the server how big the file it now holds is costs one round trip, and is the
# difference between a backup and the belief in one.
upload() {
    local name="$1" local_size remote_size
    local_size="$(stat -c %s "$STAGING/$name")"

    log "uploading $name"
    curl_ftp --ftp-create-dirs -T "$STAGING/$name" "$URL" || fail "upload of $name failed"

    remote_size="$(curl_ftp -I "$URL$name" | tr -d '\r' | sed -n 's/^Content-Length: //p' | head -1)"
    [ -n "$remote_size" ] || fail "$name uploaded, but the server will not say how big it is"
    [ "$remote_size" = "$local_size" ] ||
        fail "$name is $local_size bytes here and $remote_size there — the upload is short"

    log "verified $name ($remote_size bytes)"
}

upload "$USER_FILE"
if [ "$WANT_CORPUS" = yes ]; then
    upload "$CORPUS_FILE"
fi

# ------------------------------------------------------------------ remote retention

# Only ever after a verified upload. Pruning first, or pruning on a run whose upload failed, is how
# a retention policy turns into a deletion policy — which is why this is a line here and not a step
# somewhere in the middle. prune.sh is standalone and reads the same configuration, so it can also
# be run by hand to reclaim space now, with --dry-run to look first.
bash "$ROOT/deploy/backup/prune.sh"

# ------------------------------------------------------------------ local retention

# Three of the user store, because they are kilobytes and a local copy is occasionally the quickest
# way to answer a question. None of the corpus: a gigabyte sitting on the same disk as the original
# is not a backup of anything, it is just a gigabyte.
# '|| true' because pipefail would otherwise turn "there is nothing old to delete" into a failed
# backup, on a run that has already uploaded and verified everything.
{ ls -1 "$STAGING" 2>/dev/null | grep "^$USER_PREFIX" | sort | head -n -3 |
    while IFS= read -r f; do rm -f "$STAGING/$f"; done; } || true
rm -f "$STAGING/$CORPUS_PREFIX"*.db.gz

printf 'ok      %s  %s\n' "$(date +'%F %T')" "$USER_FILE$(corpus_suffix)" > "$STATUS"
log "backup OK: $USER_FILE$(corpus_suffix) -> $URL"
