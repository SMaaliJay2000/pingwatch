# Deploying PingWatch

One Linux server runs everything with Docker Compose: Caddy (HTTPS and the web app), the API,
the worker, PostgreSQL and a daily backup. Commands below run on the server unless they say
otherwise.

## What you need

- A server with Docker Engine and the Compose plugin. Open ports 80 and 443 (TCP) and 443 (UDP).
  Keep every other port closed except SSH.
- A domain with a DNS `A` record (and `AAAA` if the server has IPv6) pointing at the server.
- An SMTP account at Resend or Postmark, with your sending domain verified (SPF and DKIM).
- A bucket in S3-compatible storage **somewhere other than this server**, with a key that can
  only use that bucket.

## 1. Server folder and settings

Make a user for deployments, add it to the `docker` group (that group is as powerful as root),
and give it a folder:

```bash
sudo mkdir -p /opt/pingwatch/secrets
sudo chown -R "$USER": /opt/pingwatch
```

Copy `deploy/prod.env.example` to `/opt/pingwatch/.env`, fill it in, then:

```bash
chmod 600 /opt/pingwatch/.env
```

Make each secret with `openssl rand -hex 32`.

Email settings (port 587 with STARTTLS; port 465 isn't supported):

| Provider | `SMTP_HOST` | `SMTP_USERNAME` | `SMTP_PASSWORD` |
|---|---|---|---|
| Resend | `smtp.resend.com` | `resend` | your API key |
| Postmark | `smtp.postmarkapp.com` | your server API token | the same token |

## 2. The key certificate

Alert channel settings are encrypted with keys, and this certificate encrypts those keys.
When asked for an export password, type the value of `DATA_PROTECTION_CERT_PASSWORD`.

```bash
cd /opt/pingwatch
openssl req -x509 -newkey rsa:3072 -nodes -days 3650 -subj "/CN=PingWatch data protection" -keyout dp.key -out dp.crt
openssl pkcs12 -export -inkey dp.key -in dp.crt -out secrets/dataprotection.pfx
rm dp.key dp.crt
sudo chown 1654:1654 secrets/dataprotection.pfx
sudo chmod 400 secrets/dataprotection.pfx
```

(1654 is the user the containers run as.)

**Keep these three somewhere safe, away from the server and the backup storage:** the
`dataprotection.pfx` file, `DATA_PROTECTION_CERT_PASSWORD` and `BACKUP_PASSPHRASE`. The backups
don't contain the certificate. Without them a backup can't be fully restored.

**Don't replace the certificate.** The app can't yet read keys made with an older one, so every
saved alert channel would stop working.

## 3. GitHub

In the repository, under **Settings → Environments**, create an environment named `production`
(add a required reviewer if you want to approve each deployment). Add these:

| Kind | Name | Value |
|---|---|---|
| Secret | `DEPLOY_HOST` | server name or IP |
| Secret | `DEPLOY_USER` | the deployment user |
| Secret | `DEPLOY_SSH_KEY` | a private key made only for deployments |
| Secret | `DEPLOY_KNOWN_HOSTS` | the output of `ssh-keyscan your-server`, run on your own computer |
| Repository variable | `DEPLOY_ENABLED` | `true` (the deploy job is skipped until then) |
| Repository variable | `DEPLOY_PATH` | only if the folder isn't `/opt/pingwatch` |
| Repository variable | `VITE_PADDLE_CLIENT_TOKEN` | only once billing is set up |

Check the fingerprint from `ssh-keyscan` against the one the server itself shows
(`ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub`).

The images are private by default. On the server, log in once with a GitHub **classic** token
that has only `read:packages`:

```bash
docker login ghcr.io -u YOUR_GITHUB_USERNAME
```

## 4. Deploying

Push to `main`. CI builds, tests, pushes four images to GHCR (`api`, `worker`, `web`,
`backup`), copies `docker-compose.prod.yml` to the server, then runs `docker compose pull` and
`up -d`. The job fails if the API, worker and web don't come up healthy.

The API applies database migrations before it starts taking requests. On the very first start
it logs one error saying `__EFMigrationsHistory` does not exist. That is Entity Framework
looking at an empty database; the migrations follow.

**Rolling back:** on the server, with the commit id of a good build:

```bash
IMAGE_TAG=<commit-sha> docker compose -f docker-compose.prod.yml pull
IMAGE_TAG=<commit-sha> docker compose -f docker-compose.prod.yml up -d --no-build
```

This doesn't undo database migrations. If you run Compose by hand later, `latest` is used
unless you set `IMAGE_TAG`, so run `pull` first.

**Without CI:** clone the repository on the server, add `.env` and the certificate, and run
`docker compose -f docker-compose.prod.yml up -d --build`.

## 5. Watching it

- Point an **outside** uptime monitor at `https://YOUR_DOMAIN/health/ready` (API and database)
  and `https://YOUR_DOMAIN/health/worker` (checks are running). The email to `ALERT_EMAIL`
  only covers a stalled scheduler while the worker and email still work. It can't report a
  server that is down.
- `docker compose -f docker-compose.prod.yml ps` shows health. `backup` turns unhealthy when
  no backup has succeeded for 26 hours. Nothing emails you about that, so check it.
- Logs: `docker compose -f docker-compose.prod.yml logs -f api worker`. Daily JSON files for
  the last 14 days are also kept in the `logs` volume.

## 6. Backups

The `backup` service runs when it starts and then every day at `BACKUP_HOUR_UTC`. It encrypts a
database dump and the keys, uploads both, and then deletes copies older than 14 days. Also turn
on versioning or object lock in the storage if it has it, so that someone who gets into the
server can't delete the old copies.

```bash
docker compose -f docker-compose.prod.yml exec backup backup.sh now
docker compose -f docker-compose.prod.yml exec backup restore.sh list
```

The part of a name before `-db` is its STAMP.

### Restoring the database

The restore only writes to a database that doesn't exist, so keep the old one until you're sure.

```bash
cd /opt/pingwatch
docker compose -f docker-compose.prod.yml stop web api worker backup
docker compose -f docker-compose.prod.yml exec postgres psql -U pingwatch -d postgres -c "ALTER DATABASE pingwatch RENAME TO pingwatch_old"
docker compose -f docker-compose.prod.yml run --rm --no-deps --entrypoint restore.sh backup db STAMP pingwatch
docker compose -f docker-compose.prod.yml up -d --no-build
```

If the database is gone altogether (a new server), skip the rename. A new server's PostgreSQL
creates an empty `pingwatch` database; drop it before restoring:

```bash
docker compose -f docker-compose.prod.yml up -d postgres
docker compose -f docker-compose.prod.yml exec postgres psql -U pingwatch -d postgres -c "DROP DATABASE pingwatch"
```

### Restoring the keys

Needed only if the `keys` volume is lost. Do it **before** the API starts, and use the same
certificate and password as before:

```bash
docker compose -f docker-compose.prod.yml run --rm --no-deps -v pingwatch-prod_keys:/restore-keys --entrypoint restore.sh backup keys STAMP /restore-keys
```

If it says the folder isn't empty, the API has already made new keys. Stop the services, remove
them with `docker compose -f docker-compose.prod.yml rm -sf api worker backup` and
`docker volume rm pingwatch-prod_keys`, then run the command again.

Rehearse a restore from time to time. A backup that has never been restored is only a hope.

## 7. Smoke test after a deployment

- [ ] `https://YOUR_DOMAIN` shows the landing page with three plans. `http://` redirects to it.
- [ ] `/privacy`, `/terms` and `/refunds` open.
- [ ] `/health/ready` and `/health/worker` say `Healthy`.
- [ ] Response headers include `Strict-Transport-Security` and `Content-Security-Policy`.
- [ ] Sign up. The confirmation email arrives (check the spam folder) and its link uses your domain.
- [ ] Confirm, sign in, reload the page: you stay signed in.
- [ ] Add a monitor for a site that works. It turns **Up** within a minute.
- [ ] Add a keyword monitor for a word that isn't on the page. It turns **Down** and the email arrives.
- [ ] Add an email channel for another address, confirm it, and send a test alert.
- [ ] Create a status page and open it in a private window.
- [ ] Custom domain (Pro account): point a `CNAME` for a test name at `YOUR_DOMAIN`, save it on a
      published status page, then open `https://` and that name. The page shows after a few seconds
      (the first visit gets its certificate), and `https://` plus that name and `/login` goes back
      to the page instead of the sign-in.
- [ ] The browser console shows no Content Security Policy errors on any of these pages.
- [ ] `docker compose -f docker-compose.prod.yml ps` shows every service healthy.
- [ ] `backup.sh now` succeeds and `restore.sh list` shows the files.
- [ ] In the API logs, a failed sign-in from your computer and one from your phone show that
      each has its own limit (six quick attempts give `429` only on the device that made them).

## 8. Before going live

- [ ] Replace the placeholder text in the privacy, terms and refund pages
      (`web/src/features/marketing/policy-pages.tsx`) and have it checked.
- [ ] Set up Paddle: `docs/PADDLE_SETUP.md`. **Billing has never run against real Paddle, not
      even its sandbox.** Run the sandbox steps first, and replay a notification from Paddle's
      dashboard more than 5 minutes after it was sent, to confirm it is still accepted.
- [ ] Open the checkout with the browser console visible. The Content Security Policy in
      `web/Caddyfile` allows Paddle's hosts, but Paddle publishes no official list that was
      found, so a blocked address would only show up there.
- [ ] Add the outside uptime monitor.
- [ ] Restore a real backup once.

## 9. Customers' own status page domains (Pro)

A Pro customer can show a status page at a name of theirs, such as `status.example.com`. They add
a `CNAME` record for it that points at `DOMAIN`. When they save the page, the API checks that the
name resolves to an address `DOMAIN` has, and refuses it otherwise.

How the server handles it:

- Caddy has a second site that matches any other name and gets its certificate **on demand**, the
  first time someone visits. Before it asks Let's Encrypt, it asks the API
  (`/internal/custom-domain?domain=...`) whether the name belongs to a published page on the Pro
  plan. Names that don't are refused, so nobody can use up your certificate limits with made-up names.
- That address is outside `/api`, which is all Caddy forwards from the internet. Keep the API's
  port closed to the outside, as it is in `docker-compose.prod.yml`, and don't forward `/internal`.
- On a customer's domain only the status page is served. Every other address, such as `/login` or
  `/app`, goes back to the page, and the only API reachable is the one that reads a public page.
- Certificates are kept in the `caddy_data` volume and renew by themselves. Ports 80 and 443 must
  stay open: Let's Encrypt validates through them.
- A downgrade or unpublishing stops the domain at once for new certificates, and within 30 seconds
  for the page itself.

Limits to know:

- Only names with at least three parts work, because a bare domain can't have a `CNAME`.
- The check compares IP addresses, so a name behind a proxy that hides the address (Cloudflare's
  orange cloud) is refused until the proxy is off.
- DNS is checked only when a domain is saved. If a customer deletes their account or the domain
  but leaves the `CNAME` in place, another Pro customer could later point that name at their own
  page. A token the customer has to put in a `TXT` record would close this, and needs a DNS library.
