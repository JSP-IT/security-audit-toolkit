# Instructions for developers and AI agents

Security Audit Toolkit manages internal security assessments: evidence, risks, corrective actions and reports. The
server is an ASP.NET Core API on .NET 10 with PostgreSQL, and the pages are a React client in `client/` that the server
gives out.

## Build and test

```bash
docker run -d --name sat-test-pg -e POSTGRES_PASSWORD=test -p 127.0.0.1:8515:5432 postgres:18-alpine
export SAT_TEST_POSTGRES="Host=127.0.0.1;Port=8515;Username=postgres;Password=test"
dotnet build SecurityAudit.slnx                       # warnings are errors
dotnet format SecurityAudit.slnx --verify-no-changes
dotnet test --solution SecurityAudit.slnx
cd client && npm ci && npm run lint && npm run typecheck && npm test && npm run build
```

The browser test needs a running, empty installation: see [CONTRIBUTING.md](../CONTRIBUTING.md).

## Lasting rules

- **Reads what it is given.** No scanning, credential testing, exploitation or collecting from other systems. An import
  is a file that a person or an import token brings.
- **No outbound connections** except the webhooks that an administrator turns on and the single sign-on provider of the
  server's settings: no telemetry, external services, CDNs or web fonts. Anything that goes to an address that people type in
  uses `Webhooks/OutboundGate.cs`, which checks the address and never follows redirects.
- **Works alone.** Single sign-on and the shared cookie of the start page are optional. The framework checks the tokens of
  the provider: do not write that by hand.
- **Organisations are isolated in one place** (`Data/AuditDb.cs`): query filters and a check at every save. Only
  signing in, the memberships and the platform's own lists use `IgnoreQueryFilters`; the data of an organisation never
  does. The isolation test covers every endpoint and must stay complete.
- **Every endpoint names its permission** with `.Needs(Permission.…)`; the client only hides buttons.
- **Rules belong on the server.** The database refuses changes to the audit log.
- **Never claim a certification.** Reports say that they are internal assessments, and a framework mapping is a help for
  finding things, not a verdict of compliance.
- **Import adapters are versioned.** Read the format that the tool documents, refuse unknown versions clearly, and keep
  an example of each format in `examples/imports`. This application works without any of the tools.
- **Sensitive information**: do not log names, addresses or content. New texts in reports go through redaction.
- **Texts** in Finnish and English, always both, in `client/src/i18n` (pages) and `src/SecurityAudit/Reports` (reports).
  The server's English messages are never shown in the Finnish pages: give an error a code with a text (`error.…`), a
  fault of a file through `AppException.File` with its values, and a value in the audit log its name in braces. An
  import adapter writes its own words with `data.In(english, finnish)`. The tests in `client/src/test` check this.
- **Accessibility**: labels, keyboard use, never colour alone. Check both themes and a phone's width.
- **The Content Security Policy** blocks inline scripts and styles. Use `client/src/styles.css`.
- **Time**: store UTC. Due dates are dates without a time.

## In the same change

- Tests, a migration when the model changes, and a line under *Unreleased* in [CHANGELOG.md](../CHANGELOG.md).
- When the API changes: `docs/openapi.json` and the types of the client (commands in
  [CONTRIBUTING.md](../CONTRIBUTING.md)). When a setting changes: `.env.example`, `compose.yaml` and the guides in `docs/`.
- Only permissively licensed packages. **PDFsharp-MigraDoc stays at 6.2.4:** later versions are AGPL.
- Commit messages are plain English sentences, with no `Co-authored-by` or AI attribution lines.
