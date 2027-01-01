Security Audit Toolkit (in Finnish: Tietoturvakatselmus) can now take in the summaries of two desktop programs, send its events to several places, and hand over corrective actions as a file.

## What is new

- **Evidence from two desktop programs:** the privacy summary of [Document Privacy Studio](https://github.com/JSP-IT/document-privacy-studio) and the redaction summary of [Local Redact Studio](https://github.com/JSP-IT/local-redact-studio), both from 0.3.0. They have kinds and numbers, but no names or values. They support other evidence and do not prove that everything was found.
- **Corrective actions as a file.** Choose open actions and take them to another application, such as Business Checklists 0.11.0. You see first what goes to the file, and nothing is sent.
- **Up to five webhooks** in an organisation, each with its own address, secret, events and history. So a completed assessment and a critical risk can start different workflows.
- The event of a critical risk is also sent when a closed or accepted one is opened again.
- **Figures for a common start page**, such as that of [AI Security Workbench](https://github.com/JSP-IT/ai-security-workbench), when `SUMMARY_ORIGIN` is set.

All changes are in the [changelog](https://github.com/JSP-IT/security-audit-toolkit/blob/v0.3.0/CHANGELOG.md).

## Updating

Make a backup first: the update changes the database, and going back means restoring the backup. A webhook that you have stays as it is and gets the name *Webhook*. The [administration guide](https://github.com/JSP-IT/security-audit-toolkit/blob/v0.3.0/docs/administration.md) has the steps.

## Good to know

- The application does not scan, test passwords or collect anything by itself. It reads what you give it.
- The reports are internal assessments, not certifications or statements of compliance.
- Single sign-on has been tried with Keycloak 26. Other providers have not been tried.

## Getting started

```bash
git clone --branch v0.3.0 https://github.com/JSP-IT/security-audit-toolkit.git
cd security-audit-toolkit
cp .env.example .env     # set DB_PASSWORD and FILE_ENCRYPTION_KEY
docker compose up -d --build --wait
```

Open http://localhost:8510 on the same computer. The [installation guide](https://github.com/JSP-IT/security-audit-toolkit/blob/v0.3.0/docs/installation.md) has https, all settings and running without Docker.

## Downloads

`security-audit-toolkit-v0.3.0-<platform>.zip` packages for Linux (x64, Arm64), Windows (x64) and macOS (Apple silicon) include the .NET runtime; only PostgreSQL is needed besides. Check them against `SHA256SUMS`. The container image is `ghcr.io/jsp-it/security-audit-toolkit:0.3.0` (or `:0.3`).
