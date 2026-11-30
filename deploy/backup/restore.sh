#!/bin/sh
# Brings back what backup.sh saved.
#
#   restore.sh list                   the backups in storage
#   restore.sh db STAMP DATABASE      restore into a new database
#   restore.sh keys STAMP DIRECTORY   unpack the Data Protection keys into an empty folder
set -eu
set -o pipefail
. "$(dirname "$0")/common.sh"

usage() {
    echo "usage: restore.sh list | db STAMP DATABASE | keys STAMP DIRECTORY" >&2
    exit 2
}

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

case "${1:-}" in
    list)
        list_names | sort
        ;;
    db)
        [ $# -eq 3 ] || usage
        s3 cp --only-show-errors "$(location "$2-db.dump.enc")" "$work/db.dump.enc"
        # Decrypt to a file first: a wrong passphrase must fail before anything is created.
        decrypt < "$work/db.dump.enc" > "$work/db.dump"
        # Fails if the database exists, so a restore can never overwrite live data.
        createdb "$3"
        pg_restore --no-owner --exit-on-error --single-transaction --dbname="$3" "$work/db.dump"
        echo "Restored $2 into database $3"
        ;;
    keys)
        [ $# -eq 3 ] || usage
        if [ -n "$(ls -A "$3" 2>/dev/null)" ]; then
            echo "$3 is not empty" >&2
            exit 1
        fi
        s3 cp --only-show-errors "$(location "$2-keys.tar.enc")" "$work/keys.tar.enc"
        decrypt < "$work/keys.tar.enc" > "$work/keys.tar"
        mkdir -p "$3"
        tar -C "$3" -xf "$work/keys.tar"
        echo "Unpacked the keys from $2 into $3"
        ;;
    *)
        usage
        ;;
esac