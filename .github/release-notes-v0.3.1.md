Corrective actions of a security review can now also become a project.

## Changed

- The page and the documentation of corrective actions as a file name two receivers: [Business Checklists](https://github.com/JSP-IT/business-checklists) 0.11.0 for small corrections, and [Project Management](https://github.com/JSP-IT/project-management) 0.3.0 for larger work that needs several people, milestones or a budget. **The file itself is as before**, so files saved with 0.3.0 work too.

Both are optional: nothing is connected, a person moves the file, and nothing is sent back.

## Updating

Replace the image or the package. The database does not change.

## Getting started

```bash
git clone --branch v0.3.1 https://github.com/JSP-IT/security-audit-toolkit.git
cd security-audit-toolkit
cp .env.example .env     # set DB_PASSWORD and FILE_ENCRYPTION_KEY
docker compose up -d --build --wait
```

Open http://localhost:8510 on the same computer. The [installation guide](https://github.com/JSP-IT/security-audit-toolkit/blob/v0.3.1/docs/installation.md) has https, all settings and running without Docker.

## Downloads

`security-audit-toolkit-v0.3.1-<platform>.zip` packages for Linux (x64, Arm64), Windows (x64) and macOS (Apple silicon) include the .NET runtime; only PostgreSQL is needed besides. Check them against `SHA256SUMS`. The container image is `ghcr.io/jsp-it/security-audit-toolkit:0.3.1` (or `:0.3`).
