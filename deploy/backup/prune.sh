#!/usr/bin/env bash
#
# Offsite backup retention — prune old files on the FTP target.
#
# Tiered policy, applied to both kinds (the user store and the corpus):
#   - keep every backup from the last  BACKUP_KEEP_DAYS    days   (default 7)
#   - keep the newest backup of each of the last
#                                      BACKUP_KEEP_MONTHS  months (default 3)
#   - delete everything else.
#
# The two kinds arrive on different schedules — the user store nightly, the corpus weekly — so the
# same policy keeps a different number of each: about ten of the user store, about four of the
# corpus. That is the intent rather than an accident of the arithmetic. What the policy is really
# buying is the second tier: a mistake nobody noticed for a fortnight is still recoverable, which a
# rolling seven days alone would not give you.
#
# Runs at the end of backup.sh, or standalone to reclaim space now:
#   deploy/backup/prune.sh            # prune per the policy
#   deploy/backup/prune.sh --dry-run  # show what would go, delete nothing
#
# Self-contained: it reads the same configuration backup.sh reads, so it can be run on its own
# without the backup having to be the thing that invokes it. Filenames embed a sortable
# YYYY-MM-DD_HHMMSS stamp, so lexicographic order is age order.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
CONF="$ROOT/.backup/backup.env"

DRY_RUN=0
[ "${1:-}" = '--dry-run' ] && DRY_RUN=1

log()  { printf '%s  %s\n' "$(date +'%F %T')" "$*"; }
warn() { log "WARNING: $*"; }
fail() { log "ERROR: $*"; exit 1; }

# Never 'source' this file: a password is arbitrary text, and sourcing it runs whatever it happens
# to contain. The '|| true' is for the optional keys — pipefail would otherwise turn a missing one
# into a failure.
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

[ -n "$HOST" ] && [ -n "$USER" ] && [ -n "$PASS" ] ||
    fail "BACKUP_FTP_HOST / BACKUP_FTP_USER / BACKUP_FTP_PASSWORD missing in $CONF"

RPATH="${RPATH#/}"; RPATH="${RPATH%/}"
URL="ftp://$HOST:$PORT/${RPATH:+$RPATH/}"

TLS_OPTS=(--ssl-reqd)
[ "$TLS" = 'off' ] && TLS_OPTS=()

# A quoted value in a curl config file is C-escaped, so a password containing a backslash or a
# double quote has to be written the way curl reads it — otherwise curl authenticates with something
# other than what is stored and the server answers 530, which is indistinguishable from a wrong
# password. Same escaping as backup.sh, for the same reason.
curl_escape() { printf '%s' "$1" | sed 's/[\\"]/\\&/g'; }

# -K - reads the credentials from stdin, so the password is never in 'ps' and the '@' in the account
# name is never read as the start of a hostname.
curl_ftp() {
    printf 'user = "%s:%s"\n' "$(curl_escape "$USER")" "$(curl_escape "$PASS")" |
        curl -sS -K - --connect-timeout 20 "${TLS_OPTS[@]}" \
             --retry 2 --retry-delay 10 --retry-all-errors "$@"
}

# ---- the retention window -----------------------------------------------------------------------
day_cutoff="$(date -d "$KEEP_DAYS days ago" +%Y-%m-%d)"
keep_months=''
for i in $(seq 0 $((KEEP_MONTHS - 1))); do
    keep_months="$keep_months $(date -d "$(date +%Y-%m-01) -$i month" +%Y-%m)"
done

DR_NOTE=''
[ "$DRY_RUN" = 1 ] && DR_NOTE=' (dry run — nothing is deleted)'
log "policy: keep the last $KEEP_DAYS days (> $day_cutoff) + the newest of [$keep_months ]$DR_NOTE"

prune_kind() {
    local prefix="$1" listing keep f d m total kept deleted=0 verb='deleted'
    [ "$DRY_RUN" = 1 ] && verb='would delete'

    # -l is NLST: bare filenames, one per line.
    listing="$(curl_ftp -l "$URL" | tr -d '\r' | grep "^$prefix" | sort || true)"
    if [ -z "$listing" ]; then
        log "$prefix — none on the remote"
        return 0
    fi

    keep="$(mktemp)"

    # Daily tier. The stamp is YYYY-MM-DD_HHMMSS, so comparing the first ten characters as strings
    # is comparing dates.
    while IFS= read -r f; do
        [ -n "$f" ] || continue
        d="$(printf '%s' "${f#"$prefix"}" | cut -c1-10)"
        if [ "$d" \> "$day_cutoff" ]; then
            printf '%s\n' "$f" >> "$keep"
        fi
    done <<< "$listing"

    # Monthly tier: the newest of each month still inside the window.
    for m in $keep_months; do
        printf '%s\n' "$listing" | grep "^$prefix$m" | tail -1 >> "$keep" 2>/dev/null || true
    done
    sort -u "$keep" -o "$keep"

    total="$(printf '%s\n' "$listing" | grep -c . || true)"
    kept="$(grep -c . "$keep" || true)"

    while IFS= read -r f; do
        [ -n "$f" ] || continue
        grep -qxF -- "$f" "$keep" && continue

        if [ "$DRY_RUN" = 1 ]; then
            log "$verb $f"
            deleted=$((deleted + 1))
        else
            # The '+' sends DELE after curl has changed into the target directory, so a bare
            # filename is the right thing to send whatever the account's login directory is.
            if curl_ftp -Q "+DELE $f" "$URL" -o /dev/null; then
                log "deleted $f"
                deleted=$((deleted + 1))
            else
                warn "could not delete $f"
            fi
        fi
    done <<< "$listing"
    rm -f "$keep"

    log "$prefix — kept $kept, $verb $deleted of $total"
}

prune_kind 'multisudoku-user-'
prune_kind 'multisudoku-corpus-'
log 'prune done'
