Security Audit Toolkit (in Finnish: Tietoturvakatselmus) can now tell other applications when an assessment is completed, and people can sign in with the accounts that they already have. It still works alone: everything new is off until you turn it on.

## What is new

- **Webhooks.** An organisation can send a signed event when an assessment is completed or a risk becomes critical, with the redacted report if you choose so. With repeated attempts, a history and a test. AI Workflow Toolkit understands the events as they are.
- **Single sign-on** with Keycloak or another OpenID Connect provider. The provider decides the roles, and signing out works in both directions.
- **Auditors** may read the audit log of their organisation.
- **Language and theme** can follow a common start page, such as that of [AI Security Workbench](https://github.com/JSP-IT/ai-security-workbench), when the applications have the same parent domain.
- The log of the server no longer begins with an error of a missing Kerberos library.

All changes are in the [changelog](https://github.com/JSP-IT/security-audit-toolkit/blob/v0.2.0/CHANGELOG.md).

## Updating from 0.1.0

Make a backup first: the update changes the database, and going back means restoring the backup. People, assessments, evidence and passwords stay. The [administration guide](https://github.com/JSP-IT/security-audit-toolkit/blob/v0.2.0/docs/administration.md) has the steps.

## Good to know

- The application does not scan, test passwords or collect anything by itself. It reads what you give it.
- The reports are internal assessments, not certifications or statements of compliance.
- Single sign-on has been tried with Keycloak 26. Other providers have not been tried.

## Getting started

```bash
git clone --branch v0.2.0 https://github.com/JSP-IT/security-audit-toolkit.git
cd security-audit-toolkit
cp .env.example .env     # set DB_PASSWORD and FILE_ENCRYPTION_KEY
docker compose up -d --build --wait
```

Open http://localhost:8510 on the same computer. The [installation guide](https://github.com/JSP-IT/security-audit-toolkit/blob/v0.2.0/docs/installation.md) has https, all settings and running without Docker.

## Downloads

`security-audit-toolkit-v0.2.0-<platform>.zip` packages for Linux (x64, Arm64), Windows (x64) and macOS (Apple silicon) include the .NET runtime; only PostgreSQL is needed besides. Check them against `SHA256SUMS`. The container image is `ghcr.io/jsp-it/security-audit-toolkit:0.2.0` (or `:0.2`).
