# Architecture

One process serves both the pages and the API, and PostgreSQL keeps everything except the uploaded files.

```mermaid
flowchart LR
    browser["Browser<br/>React client"] -- "session cookie" --> api
    job["Your scheduled job"] -- "import token" --> api
    subgraph server["ASP.NET Core"]
        api["API /api/v1"] --> rules["Rules and permissions"]
        hourly["Hourly job"] --> rules
        sender["Webhook sender"]
        rules --> tenant["AuditDb<br/>one organisation at a time"]
    end
    tenant --> db[("PostgreSQL")]
    rules --> files[("Files<br/>optionally encrypted")]
    tenant -- "waiting events" --> sender
    sender -- "signed, only if turned on" --> receiver["Receiver of webhooks"]
    browser -. "only if turned on" .-> provider["Single sign-on provider"]
    api -. "keys and tokens" .-> provider
```

The server makes no connections to anything except its database, the webhooks that an organisation administrator has turned
on, and the single sign-on provider that the keeper of the server has set. Webhooks go through one gate,
`Webhooks/OutboundGate.cs`, because people type their addresses in. The provider's address comes from the settings of the
server and can be in a private network.

## Parts

| Folder | Content |
|---|---|
| `src/SecurityAudit/Features` | The endpoints and their rules, one file for each subject |
| `src/SecurityAudit/Data` | The model, `AuditDb` with the isolation of organisations, and the migrations |
| `src/SecurityAudit/Auth` | Sessions, permissions, passwords, two-step sign-in and [single sign-on](single-sign-on.md) |
| `src/SecurityAudit/Imports` | The reader and one versioned adapter for each report format |
| `src/SecurityAudit/Reports` | The content of a report, its PDF and CSV forms, and redaction |
| `src/SecurityAudit/Files` | Checking, naming, encrypting and storing uploads |
| `src/SecurityAudit/Jobs` | The hourly job: schedules, ended acceptances and retention |
| `src/SecurityAudit/Webhooks` | The events, their queue and signature, and the gate that they go out through |
| `src/SecurityAudit/Seed` | The ready-made categories and templates, and the demonstration data |
| `client/src` | The pages, in Finnish and English. `src/api/types.ts` is generated from the API description |
| `tests/SecurityAudit.Tests` | Tests against a real PostgreSQL |
| `client/src/test`, `client/e2e` | Tests of the pages, and the whole path in a browser |

## Isolation of organisations

1. A request to `/api/v1/organizations/{org}/…` first passes a gate that looks for the person's membership. Without one
   the answer is 404, as for an organisation that does not exist. This includes platform administrators.
2. The gate enters the organisation: the role and the id are fixed for the rest of the request.
3. Every table with data of an organisation has a query filter with that id in `AuditDb`. Without an organisation the
   filter matches nothing.
4. Saving checks that every added, changed and deleted row belongs to the same organisation, and refuses otherwise.
5. A test goes through the list of all endpoints and calls each from another organisation. It fails when a new endpoint
   is missing from it.

## Permissions

| Permission | Viewer | Contributor | Auditor | Organisation administrator |
|---|---|---|---|---|
| View: everything in the organisation, and reports | ✓ | ✓ | ✓ | ✓ |
| Contribute: results, evidence, imports, risks, own actions | | ✓ | ✓ | ✓ |
| Audit: assessments, templates, completing, accepting and closing risks, reading the audit log | | | ✓ | ✓ |
| Manage: people, settings, deleting, reopening | | | | ✓ |

The platform administrator is a separate right for organisations and accounts. It does not open the data of an
organisation: for that the person needs a membership like everyone else.

## From a gap to closing

```mermaid
stateDiagram-v2
    [*] --> Open: from a control, a finding or by hand
    Open --> InTreatment: an action starts
    InTreatment --> Pending: actions done, sent to verification
    Open --> Pending: sent to verification
    Pending --> Closed: verified by an auditor
    Pending --> InTreatment: returned with a reason
    Open --> Accepted: accepted with a reason
    InTreatment --> Accepted: accepted with a reason
    Accepted --> Open: the acceptance ends, or reopened
    Closed --> Open: reopened
```

An organisation can require that another person verifies the work than the owner of the risk or those who did its
actions (*Settings → Risk classification*). The rule is off at first, because a small organisation may have one auditor.

An assessment copies the controls of its template when it is made, so later changes to the template do not change old
results. A completed assessment is locked, and the database keeps its score.

**The score** is the weighted share of met controls: met counts as 1, partly met as ½ and not met as 0. Controls that are
not applicable or not assessed are left out.

**A risk** has a likelihood and an impact from 1 to 5. Their product is classified by the limits of the organisation.

## Choices worth knowing

- **Sessions in the database** instead of tokens in the browser: closing an account ends its sessions at once.
- **Single sign-on opens the same session as a password**: the provider's tokens are checked by the framework's own OpenID
  Connect handler and are never a session themselves. Only the ID token is kept, encrypted, for signing out. The session
  cookie stays `SameSite=Strict`: the page that opens after the provider asks for the session from this site itself.
- **The audit log is append-only in the database**: a trigger refuses updates and deletions. Only the retention rule,
  which announces itself in its transaction, removes old rows.
- **Editing at the same time**: a change sends the version of the row that the person saw. If someone else has changed
  it, the answer is 409 and nothing is overwritten.
- **Webhooks wait in the database**: an event is saved in the transaction of the change, so neither is there without the
  other. A sender takes an event for two minutes at a time, so several servers do not send it at once, and one that stopped in
  the middle is tried again. The receiver may get an event twice and recognises it from its key.
- **Imports are data, never instructions**: a file is read in memory with limits of size and depth, credentials are
  removed from the texts that are stored, and no risk is made without a person's decision.
- **Charts are plain SVG**, each with a table of the same numbers.
