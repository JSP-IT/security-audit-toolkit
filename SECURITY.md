# Security policy

Please do not open a public issue for a security problem. Report it through GitHub's
[private vulnerability reporting](https://github.com/JSP-IT/security-audit-toolkit/security/advisories/new) with the
version, a description and, if possible, steps to reproduce. Never include real assessments, evidence or credentials.

Fixes go to the latest release.

## What the application does not do

It does not scan networks, try passwords or exploit anything. It reads only what a person or an import token gives it.
There is no telemetry. The only connections that it makes to others are the webhooks that an organisation administrator has
turned on, and the single sign-on provider if the server's settings name one; at first there are none.

## How it protects the data

- **Accounts:** passwords have at least 12 characters and are stored as PBKDF2 hashes. Five wrong attempts lock the
  account for 15 minutes, and sign-ins are limited by address. Two-step sign-in works with any authenticator app and has
  single-use recovery codes. The first administrator needs a code that only the server's keeper knows.
- **Sessions:** a random value in an `HttpOnly`, `SameSite=Strict` cookie; the database has only its hash. A session ends
  after 8 hours without use and 7 days at most, and when the password changes or the account is closed.
- **Single sign-on**, if it is on: authorization code flow with PKCE, state and nonce, and the framework checks the signature,
  issuer, audience and time of every token. The return address comes from the settings, not from the request. An account is
  linked by its address, and takes a new address, only if the provider has verified it. Its earlier password, two-step
  sign-in, links and sessions end at the linking, because somebody else may have prepared the account. The provider can end the sessions here with a signed message. Two-step sign-in is then the provider's matter. See [single sign-on](docs/single-sign-on.md).
- **Rights:** the server checks the role for every request. Each endpoint names the permission that it needs, and a test
  fails when one does not.
- **Organisations:** every query is limited to the current organisation in one place, and a save that touches another
  organisation is refused. Tests try every endpoint from outside the organisation. A person who is not a member gets the
  same answer as for an organisation that does not exist, also as the platform administrator.
- **Changes from other sites:** every request that changes something needs a header that a browser does not let another
  site send.
- **Pages:** the Content Security Policy allows no inline scripts or styles, no framing and no other servers.
- **Files:** the type is checked from the content, names are cleaned, and files are only downloaded, never shown inside
  the application. Their SHA-256 is checked at every download, and they can be encrypted with AES-256-GCM.
- **Imports:** size, depth and format are limited, an unknown version is refused, and the content is shown as text only.
- **Webhooks:** private, local and reserved addresses are refused at every connection, except the hosts that the setting
  `OUTBOUND_PRIVATE_HOSTS` names. Redirects are not followed and certificates are always checked. The events are signed,
  the secret is stored encrypted, and a report in an event is always redacted. See [webhooks](docs/webhooks.md).
- **Audit log:** the database itself refuses to change or delete entries. Only the retention rule of the organisation
  removes old ones.
- **Reports and logs:** known patterns of sensitive information are replaced in reports by default. The log of the server
  has no names, addresses or content. Formulas in CSV files do not run.
- **Container:** no shell or package manager, a user without root rights, a read-only file system and no capabilities.

## Running it safely

- Serve it over https ([installation guide](docs/installation.md)). Without https, sign in only on the server itself.
- Set `FILE_ENCRYPTION_KEY` before the first upload, and keep the key apart from the backups.
- Keep `.env`, the volumes and the backups private: they contain the weak points of the organisation.
- With single sign-on, whoever manages the provider decides who gets in here. Protect it at least as well as this application,
  and require two-step sign-in there.
- Name only the hosts that you need in `OUTBOUND_PRIVATE_HOSTS`: the administrators of every organisation can send to them.
- For a database on another server set `DB_SSL_MODE=VerifyFull`.
- Redaction finds known patterns, not everything. Read a report before giving it to others.
- Never use the demonstration data for real work: its passwords are public.

## How the repository is checked

Gitleaks reads the whole history on every change and weekly. CI fails on known vulnerabilities in NuGet and npm
packages, and Dependabot follows the packages, the actions and the images. CodeQL and GitHub's secret scanning are on.
