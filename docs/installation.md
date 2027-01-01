# Installation

You need a computer with [Docker](https://docs.docker.com/engine/install/) and its Compose plugin. 1 GB of memory is
enough for a small organisation. Docker builds the application from the source code; that takes some minutes.

## 1. Settings

```bash
git clone https://github.com/JSP-IT/security-audit-toolkit.git
cd security-audit-toolkit
cp .env.example .env
chmod 600 .env
```

Open `.env` and set at least these:

| Setting | Value |
|---|---|
| `DB_PASSWORD` | Required. `openssl rand -hex 24` |
| `FILE_ENCRYPTION_KEY` | Recommended. `openssl rand -base64 32`. Set it **before the first upload**, and keep a copy in another safe place: without the key the files cannot be opened |
| `SETUP_CODE` | Any code of your own for creating the first administrator. If it is empty, the application writes one to its log |

## 2. Start

```bash
docker compose up -d --build --wait
```

Open http://localhost:8510 on the same computer. If `SETUP_CODE` is empty, find the code with
`docker compose logs app`. Create the first administrator, then the first organisation. The dashboard guides from there.

To look around first, set `DEMO_DATA=en` (or `fi`) before the first start. The passwords of the demonstration are public,
so delete it before real work: `docker compose down -v` **deletes all data** of the installation.

## 3. Encrypted connection for others

The application listens only on the computer itself until you choose otherwise. Give it to others over https:

**With the included Caddy.** Set `SITE_ADDRESS` in `.env` to the public name of the server, such as
`audit.example.com`. The name must point to the server, and ports 80 and 443 must be reachable for the certificate.

```bash
docker compose -f compose.yaml -f compose.https.yaml up -d --build --wait
```

Use the same two `-f` options in every later command, or set `COMPOSE_FILE=compose.yaml:compose.https.yaml` in `.env`.
A name that exists only inside the organisation gets a certificate from Caddy's own authority; the computers of the users
then have to trust that authority.

With these files the application itself cannot connect to anything outside. If an organisation will use
[webhooks](webhooks.md), or people sign in through a [single sign-on](single-sign-on.md) provider, add
`-f compose.webhooks.yaml` as the third file.

**With a proxy of your own.** Send the traffic to port 8510 with the headers `X-Forwarded-For` and `X-Forwarded-Proto`,
and set in `.env`:

| Setting | Value |
|---|---|
| `REQUIRE_HTTPS` | `true`: refuses unencrypted requests and marks the cookie as secure |
| `TRUSTED_PROXIES` | The address or network that the proxy's requests come from, as the application sees it. With a proxy on the same computer it is the gateway of the Compose network: `docker network inspect security-audit-toolkit_front` |

Without the right `TRUSTED_PROXIES` the application refuses every request with "Use an encrypted connection", because it
does not believe the headers of strangers.

## Without Docker

The release packages have the .NET runtime in them. They need PostgreSQL with an empty database; the tests
use version 18.

```bash
export DB_HOST=localhost DB_NAME=securityaudit DB_USER=securityaudit DB_PASSWORD=...
export DATA_PATH=/var/lib/security-audit-toolkit ASPNETCORE_URLS=http://127.0.0.1:8510
./SecurityAudit
```

Run it as a user of its own that has access only to `DATA_PATH`.

## All settings

Every setting is an environment variable. In Compose they come from `.env`. Settings marked with * can also be read from a
file: give its path in the same name with `_FILE` at the end, such as `DB_PASSWORD_FILE`.

| Setting | Default | Meaning |
|---|---|---|
| `DB_HOST`, `DB_PORT`, `DB_NAME`, `DB_USER`, `DB_PASSWORD`* | `localhost`, `5432`, `securityaudit`, `securityaudit` | The database |
| `DB_SSL_MODE` | `Prefer`, in Compose `Disable` | Use `VerifyFull` for a database on another server |
| `DB_SSL_ROOT_CERT` | | The certificate authority of the database, a path |
| `DB_POOL_SIZE` | `30` | The most connections to the database |
| `DATA_PATH` | `data`, in the image `/data` | The folder of the uploaded files |
| `SETUP_CODE`* | made at the start | The code for the first administrator |
| `FILE_ENCRYPTION_KEY`* | | 32 bytes in base64. Encrypts new uploads |
| `REQUIRE_HTTPS` | `false` | Refuses unencrypted requests |
| `TRUSTED_PROXIES` | | Addresses or networks, separated with commas |
| `OUTBOUND_PRIVATE_HOSTS` | | Hosts that [webhooks](webhooks.md) can reach in a private network and without https, separated with commas. `*.example.com` means all names under it |
| `SUMMARY_ORIGIN` | | The address of AI Security Workbench, such as `https://workbench.example.com`, whose start page may read [the summary](api.md#numbers-for-a-start-page). Exactly one origin, without a slash at the end |
| `OIDC_ISSUER`, `OIDC_CLIENT_ID`, `OIDC_CLIENT_SECRET`*, `OIDC_PROVIDER_NAME`, `OIDC_ORGANIZATION`, `OIDC_ALLOW_HTTP` | | [Single sign-on](single-sign-on.md) |
| `PUBLIC_URL` | | Where people open the application, without a path: `https://audit.example.com`. Single sign-on needs it, and the [file of corrective actions](corrective-actions.md) gets links to the risks from it |
| `AUTH_LOCAL_LOGIN` | `true` | `false` turns passwords off. Needs single sign-on |
| `MAX_UPLOAD_MB` | `25` | The largest file, 1–200 |
| `SIGN_INS_PER_MINUTE` | `10` | Sign-in attempts from one address |
| `DEMO_DATA` | `false` | `en` or `fi` adds demonstration data to an empty database |
| `TZ` | `Europe/Helsinki` in Compose | Decides when a day changes, for example for due dates |
| `BIND_ADDRESS`, `HTTP_PORT` | `127.0.0.1`, `8510` | Compose only: where the application listens |
| `SITE_ADDRESS`, `HTTPS_BIND`, `HTTPS_PORT`, `HTTP_REDIRECT_PORT` | `0.0.0.0`, `443`, `80` | `compose.https.yaml` only |
