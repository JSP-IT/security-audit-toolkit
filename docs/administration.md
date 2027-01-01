# Administration

## People and roles

| Role | Can |
|---|---|
| Viewer | See everything in the organisation and download reports |
| Contributor | Also assess controls, add evidence, import reports, register risks and do actions |
| Auditor | Also make assessments, templates and schedules, complete assessments, accept risks and close them, and read the audit log |
| Organisation administrator | Also manage people, settings, import tokens and webhooks, delete, and reopen |
| Platform administrator | Create organisations and accounts. Sees the data of an organisation only as its member |

Add people in *Settings → People*. The application sends no email: it shows a **password link**, which you give to the
person in a safe way. It works once, for 7 days. A new link is also the way to a forgotten password. If the account is
used in several organisations, only the platform administrator can make the link.

**Nobody can sign in as the platform administrator any more?** On the server, make a new link. This also turns off the
two-step sign-in of that account, and leaves a line in the platform log.

```bash
docker compose run --rm app --recover admin@example.com
```

With single sign-on this works too, also when the provider is lost: see
[single-sign-on.md](single-sign-on.md#if-the-provider-is-lost).

## Single sign-on

People can sign in through Keycloak or another OpenID Connect provider, which then decides their roles and, if you want it,
the second step of signing in. A person who signs in that way for the first time loses the local password. How to turn it on, the names of the roles, and what happens to the accounts that are already
here is in [single-sign-on.md](single-sign-on.md).

## Backup

Back up three things together: the database, the files and the `FILE_ENCRYPTION_KEY`. Keep the key apart from the rest.

```bash
docker compose exec -T db pg_dump -U securityaudit -Fc securityaudit > database.dump
docker run --rm -v security-audit-toolkit_files:/data:ro -v "$PWD:/backup" postgres:18-alpine \
  tar -czf /backup/files.tar.gz -C /data .
```

The backups contain the weak points of the organisation: encrypt them and limit who can read them. Files that were
uploaded before the key was set are not encrypted.

## Restore

Into a new installation with the same `.env`, or over the old one, whose data is **replaced**:

```bash
docker compose up -d --build --wait
docker compose stop app
docker compose exec -T db pg_restore -U securityaudit -d securityaudit --clean --if-exists < database.dump
docker run --rm -v security-audit-toolkit_files:/data -v "$PWD:/backup:ro" postgres:18-alpine \
  sh -c 'find /data -mindepth 1 -delete && tar -xzf /backup/files.tar.gz -C /data'
docker compose up -d --wait
```

Then open an assessment and download one piece of evidence: the application compares its checksum at every download.
Practise this before you need it.

## Update

```bash
git pull
docker compose up -d --build --wait
```

Make a backup first. The application updates the database when it starts. Going back to an older version means restoring
the backup.

## Retention

*Settings → Retention and redaction* decides how long completed assessments, expired evidence and the audit log are kept.
At first nothing is deleted. The rules run every hour, and what they delete cannot be brought back, except from a backup.
Risks are kept until an administrator deletes them. Deleting an organisation removes all its data and files at once.

Backups have the deleted data until they are removed too. Decide their age as well.

## Redaction

In reports the application replaces email addresses, IP and MAC addresses, account numbers, Finnish identity codes, keys,
tokens and passwords, and the words that the organisation lists itself. A text document can also be downloaded as a
redacted copy. Redaction finds known patterns only: **read the document before giving it to others**.

Credentials are always removed from the findings of imported reports. The original file is kept unchanged as evidence.

## Reports from a scheduled job

An organisation administrator makes a token in *Settings → Import tokens*. It can only send reports, and it expires.

```bash
curl --fail -H "Authorization: Bearer $SAT_TOKEN" -F file=@report.json https://audit.example.com/api/v1/ingest
```

The report becomes evidence, and its findings wait for a person's decision. Sending the same file again answers 409.
The formats are in [import-formats.md](import-formats.md).

## Webhooks

An organisation administrator can send signed events to another application in *Settings → Webhooks*: how to connect one is in
[webhooks.md](webhooks.md). For the administrator of the server:

- Receivers in your own network must be named in `OUTBOUND_PRIVATE_HOSTS`. The setting is the same for all organisations, so
  the administrators of each can send to those hosts. When a host is removed from it, sending there stops.
- With `compose.https.yaml` add `compose.webhooks.yaml`. Without it nothing gets out, and the history says that there is no
  connection.
- The secrets are encrypted with the keys in the `keys` folder of the files volume. If you restore the database without the
  files, set the secrets again. The same is true for two-step sign-in.

## Together with other applications

This application works alone. If it runs beside others under the same parent domain, such as `audit.example.com` and
`workflows.example.com`, they can share the language and the theme: what a person chooses in one holds in all of them.

The start page of AI Security Workbench makes a cookie for it, `workbench_preferences`, for example
`language=fi&theme=dark&domain=example.com`. This application never makes the cookie. When it is there, its values win over
the person's earlier choices, and the application's own switches write the new choice to it. A page that is already open
takes a change into use when the person comes back to it, without losing what is being written. The language is also saved
for the person's account. The cookie has nothing secret, and there is nothing to set.

The start page can also show a few numbers from here, such as the open critical risks and the overdue actions. For that, set
`SUMMARY_ORIGIN` to the address of AI Security Workbench and start the application again. Each person sees the numbers of
their own organisations, and only while they are signed in here. What is told, and why it is safe, is in
[api.md](api.md#numbers-for-a-start-page).

Open actions can be taken to a checklist or a project of another application as a file, by hand: see [corrective-actions.md](corrective-actions.md).

## Watching

- `GET /health` answers 200 when the application and its database work.
- `docker compose logs app` has errors without names or content. Who did what is in the audit log of the organisation, and
  sign-ins, accounts and organisations are in *Platform log*.
- **"The file has changed in the storage, or the key is another one"**: the file does not match its checksum. Check that
  `FILE_ENCRYPTION_KEY` is the one that was used at the upload, then restore the file from a backup.
- **"Use an encrypted connection"** at every request: see `TRUSTED_PROXIES` in [installation.md](installation.md).
