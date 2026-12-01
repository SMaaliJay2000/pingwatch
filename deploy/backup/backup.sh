#!/bin/sh
# Dumps the database, packs the Data Protection keys, encrypts both and uploads them to
# S3-compatible storage. Copies older than BACKUP_KEEP_DAYS are then deleted.
#
#   backup.sh       back up now, then every day at BACKUP_HOUR_UTC
#   backup.sh now   back up once and exit
set -eu
set -o pipefail
. "$(dirname "$0")/common.sh"

KEEP_DAYS="${BACKUP_KEEP_DAYS:-14}"
HOUR="${BACKUP_HOUR_UTC:-2}"

back_up() {
    stamp=$(date -u +%Y%m%dT%H%M%SZ)
    work=$(mktemp -d)
    trap 'rm -rf "$work"' EXIT

    pg_dump --format=custom --file="$work/db.dump"
    encrypt < "$work/db.dump" > "$work/db.dump.enc"
    # Without the keys, the alert channel settings in the dump can't be read.
    tar -C /keys -cf - . | encrypt > "$work/keys.tar.enc"

    s3 cp --only-show-errors "$work/db.dump.enc" "$(location "$stamp-db.dump.enc")"
    s3 cp --only-show-errors "$work/keys.tar.enc" "$(location "$stamp-keys.tar.enc")"
    echo "Backup $stamp uploaded"

    # Only reached after both uploads worked, so failures never eat into the old copies.
    prune
    date -u +%s > /tmp/last-success
}

prune() {
    cutoff=$(date -u -d "@$(($(date -u +%s) - KEEP_DAYS * 86400))" +%Y%m%dT%H%M%SZ)
    names=$(list_names)
    for name in $names; do
        case "$name" in
            [0-9]*T[0-9]*Z-db.dump.enc | [0-9]*T[0-9]*Z-keys.tar.enc) ;;
            *) continue ;;
        esac
        if expr "${name%%-*}" "<" "$cutoff" > /dev/null; then
            s3 rm --only-show-errors "$(location "$name")"
            echo "Deleted old backup file $name"
        fi
    done
}

if [ "${1:-}" = "now" ]; then
    back_up
    exit 0
fi

# Each run is a separate process, so "set -e" stops a failed one without stopping this loop.
# ponytail: nothing emails when a backup fails; the container turns unhealthy. Add an alert
# when someone other than the person who checks `docker compose ps` needs to know.
while true; do
    "$0" now || echo "Backup FAILED" >&2
    now=$(date -u +%s)
    next=$((now - now % 86400 + HOUR * 3600))
    if [ "$next" -le "$now" ]; then
        next=$((next + 86400))
    fi
    sleep $((next - now))
done