# Shared by backup.sh and restore.sh. PostgreSQL reads PGHOST, PGUSER, PGPASSWORD and
# PGDATABASE by itself, and the AWS tool reads AWS_ACCESS_KEY_ID and AWS_SECRET_ACCESS_KEY.
: "${S3_BUCKET:?S3_BUCKET is not set}"
: "${BACKUP_PASSPHRASE:?BACKUP_PASSPHRASE is not set}"

PREFIX="${S3_PREFIX:-pingwatch}"

# S3_ENDPOINT is for storage other than Amazon's, such as Cloudflare R2 or Backblaze B2.
s3() {
    if [ -n "${S3_ENDPOINT:-}" ]; then
        aws --endpoint-url "$S3_ENDPOINT" s3 "$@"
    else
        aws s3 "$@"
    fi
}

location() {
    echo "s3://$S3_BUCKET/$PREFIX/$1"
}

list_names() {
    # "aws s3 ls" lines are: date, time, size, name.
    s3 ls "$(location '')" | awk '{print $4}'
}

encrypt() {
    openssl enc -aes-256-cbc -salt -pbkdf2 -iter 200000 -pass env:BACKUP_PASSPHRASE
}

decrypt() {
    openssl enc -d -aes-256-cbc -pbkdf2 -iter 200000 -pass env:BACKUP_PASSPHRASE
}