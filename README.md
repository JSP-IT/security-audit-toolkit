# Security Audit Toolkit

[![CI](https://github.com/JSP-IT/security-audit-toolkit/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/JSP-IT/security-audit-toolkit/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/JSP-IT/security-audit-toolkit)](https://github.com/JSP-IT/security-audit-toolkit/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)
![React 19](https://img.shields.io/badge/React-19-087ea4)
![TypeScript](https://img.shields.io/badge/TypeScript-6-3178c6)
![PostgreSQL 18](https://img.shields.io/badge/PostgreSQL-18-4169e1)

A self-hosted application for a company's own **security assessments** (in Finnish: **Tietoturvakatselmus**). Go through
the controls of a template, collect the evidence, register the risks, follow the corrective actions to the end, and give
the management a report that shows how things have improved.

For small and medium-sized companies, their IT, and service providers who do this for several customers. Finnish and
English, light and dark, on a computer and a phone. Needs no external services and has no telemetry.

![The dashboard: latest result, open risks and actions, results over time and by category](docs/screenshots/dashboard.png)

> **What it is not.** It does not scan networks, test passwords or look for holes: it reads only what you give it. Its
> reports are internal assessments, not certifications or statements of compliance.

## What it does

| | |
|---|---|
| **Assessments** | 39 ready-made controls in 13 categories, from access rights and backups to staff awareness. Three templates, or your own. Repeats on a schedule |
| **Evidence** | Documents with versions, owners and expiry dates, linked to the controls they support. A checksum at every download, optional encryption, redacted copies |
| **Risks** | Likelihood × impact with your own limits, owners, due dates, comments and attachments. Closed after verification, or accepted with a reason and an end date |
| **Actions** | Who does what and when. The dashboard shows what is late |
| **Imports** | Reports of other tools become evidence, and their findings wait for your decision |
| **Reports** | Executive summary, technical report, action plan and comparison as PDF, CSV and JSON |
| **Webhooks** | Signed messages to another application when an assessment is completed or a risk becomes critical. Off at first |
| **Single sign-on** | With Keycloak or another OpenID Connect provider, which then decides the roles. Off at first |
| **Organisations** | Several in one installation, isolated from each other, with five roles and an audit log that cannot be changed |

## Try it

You need Docker with Compose. The first start builds the application and takes some minutes.

```bash
git clone https://github.com/JSP-IT/security-audit-toolkit.git
cd security-audit-toolkit
cp .env.example .env
sed -i "s/^DB_PASSWORD=.*/DB_PASSWORD=$(openssl rand -hex 24)/; s/^DEMO_DATA=.*/DEMO_DATA=en/" .env
docker compose up -d --build --wait
```

Open http://localhost:8510 and sign in as `admin@example.com`, `auditor@example.com`, `contributor@example.com` or
`viewer@example.com` with the password `demo-password-1234`. `docker compose down -v` removes the demonstration and all
its data.

**For real use** leave `DEMO_DATA=false` and follow the [installation guide](docs/installation.md): it has the encryption
key, https and the first administrator.

## Pictures

| Assessing the controls | The risk matrix |
|---|---|
| ![An open control with its result, notes and evidence](docs/screenshots/assessment.png) | ![Risks by likelihood and impact, and the list of risks](docs/screenshots/risks.png) |
| **A risk and its actions** | **Findings of an imported report** |
| ![A risk with its remediation actions and history](docs/screenshots/risk.png) | ![Findings waiting for a decision](docs/screenshots/import.png) |
| **The executive summary (PDF)** | **Dark theme** |
| ![First page of the executive summary](docs/screenshots/report.png) | ![The dashboard in the dark theme](docs/screenshots/dashboard-dark.png) |
| **Corrective actions for another application** | **Reports** |
| ![Choosing open actions for a file, with a preview of what goes to it](docs/screenshots/corrective-actions.png) | ![Reports for the management and for the technical staff](docs/screenshots/reports.png) |

The same pictures in Finnish are in [docs/screenshots/fi](docs/screenshots/fi).

## Imports

The application reads the reports of these open-source tools, and works without all of them:

- [configuration-baseline](https://github.com/JSP-IT/configuration-baseline): settings that differ from the approved ones
- [data-retention-auditor](https://github.com/JSP-IT/data-retention-auditor): files kept over their retention period
- [restore-evidence](https://github.com/JSP-IT/restore-evidence): results of backup restore tests
- [sbom-release-diff](https://github.com/JSP-IT/sbom-release-diff): changes in the components of a software release
- [Document Privacy Studio](https://github.com/JSP-IT/document-privacy-studio): hidden information of a document, in a
  summary without names or values
- [Local Redact Studio](https://github.com/JSP-IT/local-redact-studio): how a file was redacted, as supporting evidence

It also reads an asset inventory as CSV, and the findings of any script in a small JSON format. An unknown version of a
format is refused. See [import formats](docs/import-formats.md).

## Documentation

- [Installation](docs/installation.md): Docker Compose, https, every setting, without Docker
- [Administration](docs/administration.md): roles, backup and restore, updates, retention, redaction
- [Single sign-on](docs/single-sign-on.md): settings, an example with Keycloak, roles
- [Reports](docs/reports.md): what they contain and how the result is counted
- [Import formats](docs/import-formats.md), [corrective actions as a file](docs/corrective-actions.md),
  [webhooks](docs/webhooks.md) and [API](docs/api.md)
- [Architecture](docs/architecture.md): the parts, and how organisations are isolated
- [Security policy](SECURITY.md), [contributing](CONTRIBUTING.md) and [changelog](CHANGELOG.md)

## Limits of this version

- It sends no email. Password links are given to people by hand, and due dates are seen on the dashboard.
- An organisation has at most five webhooks, and there are two events.
- Uploaded files are not checked for malware. They are only downloaded, never opened by the server or shown in a page.
- Redaction finds known patterns, not everything. Read a report before giving it to others.

## License

[MIT](LICENSE) © JSP-IT Solutions
