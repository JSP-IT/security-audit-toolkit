First release of Security Audit Toolkit (in Finnish: Tietoturvakatselmus), a self-hosted application for a company's own security assessments: go through controls, collect evidence, register risks, follow the corrective actions and give the management a report. In Finnish and English.

## Highlights

- **Assessments** from ready-made templates (39 controls in 13 categories) or your own, repeated on a schedule, with results that can be compared over time.
- **Evidence** with versions, owners and expiry dates, linked to the controls it supports.
- **Risks and actions** from finding to verification, or acceptance with a reason and an end date.
- **Imports** of reports that you supply, including those of configuration-baseline, data-retention-auditor, restore-evidence and sbom-release-diff. Unknown versions are refused.
- **Reports** as PDF, CSV and JSON: executive summary, technical report, action plan and comparison.
- **Several organisations** in one installation, isolated from each other, with five roles, two-step sign-in and an append-only audit log.
- **Self-hosted**: Docker Compose and PostgreSQL. No external services or telemetry.

## Good to know

- The application does not scan, test passwords or collect anything by itself. It reads what you give it.
- The reports are internal assessments, not certifications or statements of compliance. References to frameworks are a help for finding requirements.
- It sends no email: password links are given to people by hand, and due dates are seen on the dashboard.
- There is no single sign-on yet.

## Getting started

```bash
git clone --branch v0.1.0 https://github.com/JSP-IT/security-audit-toolkit.git
cd security-audit-toolkit
cp .env.example .env     # set DB_PASSWORD and FILE_ENCRYPTION_KEY
docker compose up -d --build --wait
```

Open http://localhost:8510 on the same computer. The [installation guide](https://github.com/JSP-IT/security-audit-toolkit/blob/v0.1.0/docs/installation.md) has https, all settings and running without Docker, and the [administration guide](https://github.com/JSP-IT/security-audit-toolkit/blob/v0.1.0/docs/administration.md) has backups and updates.

## Downloads

`security-audit-toolkit-v0.1.0-<platform>.zip` packages for Linux (x64, Arm64), Windows (x64) and macOS (Apple silicon) include the .NET runtime; only PostgreSQL is needed besides. Check them against `SHA256SUMS`. The container image is `ghcr.io/jsp-it/security-audit-toolkit:0.1.0` (or `:0.1`).
