# Contributing

Never include real assessments, evidence or names in issues, tests or pictures. Report security problems as described in
[SECURITY.md](SECURITY.md), not in public issues.

## Setup

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) in exactly the version of `global.json`, because the
locked package versions follow it, [Node.js](https://nodejs.org) 26 and Docker for the PostgreSQL database.

```bash
docker run -d --name sat-test-pg -e POSTGRES_PASSWORD=test -p 127.0.0.1:8515:5432 postgres:18-alpine
export SAT_TEST_POSTGRES="Host=127.0.0.1;Port=8515;Username=postgres;Password=test"

# The server with demonstration data, and in another terminal the pages with live updates (http://localhost:5173)
DB_HOST=127.0.0.1 DB_PORT=8515 DB_USER=postgres DB_PASSWORD=test DEMO_DATA=en \
  dotnet run --project src/SecurityAudit --urls http://127.0.0.1:5090
cd client && npm ci && npm run dev
```

## Before a pull request

```bash
dotnet build SecurityAudit.slnx                       # warnings are errors
dotnet format SecurityAudit.slnx --verify-no-changes
dotnet test --solution SecurityAudit.slnx             # each test has a PostgreSQL database of its own
dotnet run scripts/check-licenses.cs
cd client && npm run lint && npm run typecheck && npm test && npm run build && npm run licenses
```

The browser test goes through the whole application from an empty installation, with the Google Chrome of the computer:

```bash
cp .env.example .env          # set DB_PASSWORD, and SETUP_CODE=ci-setup-code
docker compose up -d --build --wait
cd client && E2E_URL=http://127.0.0.1:8510 E2E_SETUP_CODE=ci-setup-code npm run e2e
docker compose down -v        # deletes the test installation with its data
```

After a change to the pages, take the pictures of the README again in both languages, and look at them:

```bash
docker build -t security-audit-toolkit:local .
scripts/screenshots.sh
```

## Guidelines

The lasting rules, for people and for AI agents, are in
[.github/copilot-instructions.md](.github/copilot-instructions.md). [docs/architecture.md](docs/architecture.md) tells
how the parts fit together.

- **API:** after a change to an endpoint, write the API description again and the types of the client from it:
  `UPDATE_OPENAPI=$PWD/docs/openapi.json dotnet test --solution SecurityAudit.slnx --filter-method '*published*'`, then
  `cd client && npm run api-types`.
- **Data model:** a change needs a migration:
  `dotnet tool restore && dotnet ef migrations add <Name> --project src/SecurityAudit --output-dir Data/Migrations`.
  A test migrates an empty database and checks that the audit log is still protected.
- **Import adapters:** add the adapter in `src/SecurityAudit/Imports`, an example in `examples/imports`, tests for a good
  file, an unknown version and a damaged file, and a section in [docs/import-formats.md](docs/import-formats.md).
- **Texts:** every text in both languages. A test checks that no message of the server is without a Finnish text.
- **Packages:** only permissive licences; both licence checks run in CI. **PDFsharp-MigraDoc stays at 6.2.4:** later
  versions are AGPL.
- Update [CHANGELOG.md](CHANGELOG.md) under *Unreleased*.

## Releases

Maintainers update `VERSION` and the version of `client/package.json`, move the *Unreleased* entries of the changelog
under the new version, add `.github/release-notes-vX.Y.Z.md`, and push a `vX.Y.Z` tag after the changes are merged. The
release workflow tests, builds the packages for each platform, and publishes the GitHub release and the container image.

Contributions are licensed under the [MIT License](LICENSE).
