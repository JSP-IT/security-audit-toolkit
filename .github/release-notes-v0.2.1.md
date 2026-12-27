A small release of Security Audit Toolkit (in Finnish: Tietoturvakatselmus): the Finnish pages call the role *Auditor* **Auditoija** everywhere. Its rights are the same, and nothing changes in the English pages.

What was new in 0.2 is told in the [notes of 0.2.0](https://github.com/JSP-IT/security-audit-toolkit/releases/tag/v0.2.0), and all changes are in the [changelog](https://github.com/JSP-IT/security-audit-toolkit/blob/v0.2.1/CHANGELOG.md).

## Updating

From 0.2.0 the database does not change. From 0.1.0 it does: make a backup first, because going back means restoring it. The [administration guide](https://github.com/JSP-IT/security-audit-toolkit/blob/v0.2.1/docs/administration.md) has the steps.

## Good to know

- The application does not scan, test passwords or collect anything by itself. It reads what you give it.
- The reports are internal assessments, not certifications or statements of compliance.
- Single sign-on has been tried with Keycloak 26. Other providers have not been tried.

## Getting started

```bash
git clone --branch v0.2.1 https://github.com/JSP-IT/security-audit-toolkit.git
cd security-audit-toolkit
cp .env.example .env     # set DB_PASSWORD and FILE_ENCRYPTION_KEY
docker compose up -d --build --wait
```

Open http://localhost:8510 on the same computer. The [installation guide](https://github.com/JSP-IT/security-audit-toolkit/blob/v0.2.1/docs/installation.md) has https, all settings and running without Docker.

## Downloads

`security-audit-toolkit-v0.2.1-<platform>.zip` packages for Linux (x64, Arm64), Windows (x64) and macOS (Apple silicon) include the .NET runtime; only PostgreSQL is needed besides. Check them against `SHA256SUMS`. The container image is `ghcr.io/jsp-it/security-audit-toolkit:0.2.1` (or `:0.2`).
