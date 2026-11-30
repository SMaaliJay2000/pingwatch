# The same PostgreSQL major version as the server, so pg_dump matches it.
FROM postgres:16-alpine
RUN apk add --no-cache aws-cli openssl
COPY common.sh backup.sh restore.sh /opt/backup/
# Scripts checked out on Windows may have CRLF line endings, which sh can't run.
RUN sed -i 's/\r$//' /opt/backup/*.sh && chmod +x /opt/backup/backup.sh /opt/backup/restore.sh
# A new volume takes the owner of the folder it is first mounted on. These must belong to
# the app's user, whichever container gets there first.
RUN mkdir -p /keys /restore-keys && chown 1654:1654 /keys /restore-keys
ENV PATH="/opt/backup:$PATH" \
    HOME=/tmp \
    AWS_DEFAULT_REGION=us-east-1 \
    AWS_REQUEST_CHECKSUM_CALCULATION=when_required \
    AWS_RESPONSE_CHECKSUM_VALIDATION=when_required
# The app's user, which owns the key files.
USER 1654:1654
# The PostgreSQL image stops with SIGINT, which a shell waiting on "sleep" ignores.
STOPSIGNAL SIGTERM
# Unhealthy when no backup has succeeded for a day, plus two hours of slack.
HEALTHCHECK --interval=5m --timeout=10s --start-period=10m --retries=1 \
  CMD ["sh", "-c", "test $(($(date -u +%s) - $(cat /tmp/last-success))) -lt 93600"]
ENTRYPOINT ["backup.sh"]
CMD []