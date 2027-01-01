# Changelog

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the versions follow
[Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.3.1] - 2027-01-01

### Changed

- The page and the docs of [corrective actions as a file](docs/corrective-actions.md) also name Project Management, which makes a
  project from the same file. Small corrections suit Business Checklists, and larger work suits a project. The file is as
  before.

## [0.3.0] - 2027-01-01

### Added

- **Imports from two desktop programs**: the privacy summary of Document Privacy Studio and the redaction summary of Local
  Redact Studio. They have counts but no names or values. The summary can also be of a PDF
  file. The full report of Document Privacy Studio is refused, because an import keeps the original file. See
  [import formats](docs/import-formats.md).
- **Several webhooks**: an organisation can have five, each with its own name, address, secret, events and history, so that
  one workflow handles the completed assessments and another one the critical risks. The list tells how many events failed
  in the last 7 days, and the history has a filter. The address `/webhook` of the API works as before and means the oldest
  one. A webhook that you already have is kept and named *Webhook*.
- **Numbers for a start page**: `GET /api/v1/summary` tells how many critical and open risks, overdue actions, new findings
  and failed webhooks there are in the person's own organisations, and to administrators when the import tokens end. No
  names of people, no titles. The setting `SUMMARY_ORIGIN` lets the start page of AI Security Workbench read it; without it
  nothing changes. See [API](docs/api.md#numbers-for-a-start-page).
- **Corrective actions as a file**: whoever can edit an action can choose open actions in *Actions* or on the page of a risk
  and save them for another application, such as Business Checklists. The page shows first what goes to the file. Assignees
  and owners are not in it, and nothing is sent. See [the format](docs/corrective-actions.md). `PUBLIC_URL` now gives the
  links in the file too, also without single sign-on.

### Changed

- The event `risk.critical` is also sent when a closed or accepted critical risk is opened again, and when the acceptance
  of a critical risk ends. Until now the receiver did not hear of them.

## [0.2.1] - 2026-12-27

### Changed

- The Finnish name of the role *Auditor* is **Auditoija** everywhere. It was *Katselmoija*, which was hard to tell from the
  assessment itself, *katselmus*. The rights of the role are the same.

## [0.2.0] - 2026-12-27

### Added

- **Webhooks**: an organisation can send signed events to another application, such as AI Workflow Toolkit, when an assessment
  is completed or a risk becomes critical, with the redacted report if the administrator so chooses. With repeated attempts,
  a history and a test. Off until an organisation administrator turns it on. See [webhooks](docs/webhooks.md).
- The setting `OUTBOUND_PRIVATE_HOSTS` for receivers in your own network, and `compose.webhooks.yaml`, which gives the
  application a way out when it is used with `compose.https.yaml`.
- **Single sign-on** with Keycloak or another OpenID Connect provider, off at first. The provider decides the roles,
  passwords can be turned off, and signing out works in both directions. See [single sign-on](docs/single-sign-on.md).
- **Language and theme shared with other applications** under the same parent domain, when the start page of AI Security
  Workbench is in use. Alone nothing changes. See [administration](docs/administration.md#together-with-other-applications).

### Changed

- The setup page of the first administrator is open until there is a platform administrator, not only until there is a user.
- An auditor may read the audit log of the organisation, in *Settings → Audit log*.

### Fixed

- The start no longer writes an error of the library `libgssapi_krb5` to the log. It had no effect on anything.
- A viewer who opens the address of the import form is told that the role does not allow it. The server refused the import
  before too, but only after the form had been filled in.

## [0.1.0] - 2026-12-27

First version.

### Added

- **Assessments** from templates: 39 ready-made controls in 13 categories, three templates in Finnish and English,
  templates and categories of your own, weighted results, history of each control, review and locking at completion.
- **Recurring assessments** that are created before their due date.
- **Evidence** with versions, owners, collection and expiry dates, links to controls and risks, checksums, optional
  encryption and redacted copies.
- **Risks** with a configurable 5 × 5 classification, owners, due dates, remediation instructions, comments, attachments,
  acceptance with a reason and an end date, and verification before closing.
- **Remediation actions** with an assignee and a due date.
- **Imports** of the reports of configuration-baseline, data-retention-auditor, restore-evidence and sbom-release-diff, an
  asset inventory (CSV) and findings of your own (JSON), in the pages or from a scheduled job with a token.
- **Dashboard** with results over time, risks by severity and month, results by category, evidence and due dates.
- **Reports**: executive summary, technical report, action plan and comparison as PDF, CSV and JSON.
- **Organisations** isolated from each other, five roles, two-step sign-in and an audit log that cannot be changed.
- Retention rules, Docker Compose with optional https, demonstration data, and pages in Finnish and English with a light
  and a dark theme.

[Unreleased]: https://github.com/JSP-IT/security-audit-toolkit/compare/v0.3.1...HEAD
[0.3.1]: https://github.com/JSP-IT/security-audit-toolkit/compare/v0.3.0...v0.3.1
[0.3.0]: https://github.com/JSP-IT/security-audit-toolkit/compare/v0.2.1...v0.3.0
[0.2.1]: https://github.com/JSP-IT/security-audit-toolkit/compare/v0.2.0...v0.2.1
[0.2.0]: https://github.com/JSP-IT/security-audit-toolkit/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/JSP-IT/security-audit-toolkit/releases/tag/v0.1.0
