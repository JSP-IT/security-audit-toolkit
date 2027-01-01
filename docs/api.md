# API

The pages use the same API as everyone else. Its description (OpenAPI 3.1) is in [openapi.json](openapi.json), and an
installation gives it at `/openapi/v1.json`. Everything is under `/api/v1`, in JSON.

Before version 1.0 the API can change in any release; the [changelog](../CHANGELOG.md) tells when it does.

## Sending reports with a token

For scheduled jobs. The only endpoint that accepts a token:

```bash
curl --fail -H "Authorization: Bearer $SAT_TOKEN" -F file=@report.json https://audit.example.com/api/v1/ingest
```

| Field | Meaning |
|---|---|
| `file` | The report, at most 10 MB |
| `adapter` | Optional: the format, such as `restore-evidence`. Without it the format is recognised from the content |

The answer is `{"id": "…"}`. Tokens are made in *Settings → Import tokens* and belong to one organisation.

## Being told about events

An organisation can have webhooks, so nothing has to ask for news in turns. The format, the signature and the attempts are
in [webhooks.md](webhooks.md).

## Numbers for a start page

`GET /api/v1/summary` tells a signed-in person in a few numbers whether something needs attention. AI Security Workbench
reads it for its start page, and any page of your own can do the same.

```json
{
  "version": 1,
  "items": [
    { "key": "risks.critical", "value": 1, "unit": "count", "attention": true, "path": "/o/019ad8f0-…/risks?severity=critical&open=true" }
  ],
  "keys": [
    { "key": "importToken", "name": "AI Workflow Toolkit", "expiresOn": "2027-12-27", "path": "/o/019ad8f0-…/settings/tokens" }
  ]
}
```

| `key` | What is counted | `attention` |
|---|---|---|
| `risks.critical` | Critical risks that are not closed or accepted | When there is one |
| `risks.open` | All risks that are not closed or accepted | |
| `actions.overdue` | Actions that are past their due date and not done. Those of accepted risks do not count | When there is one |
| `findings.new` | Findings of imports that wait for a decision | |
| `webhooks.failed` | Events that could not be delivered in the last 7 days. Only for organisation administrators | When there is one |

The values are sums over the organisations where the person is a member. No page shows several organisations at once, so
`path` opens the one where there is most to see. `keys` are the import tokens that still work, and only an organisation
administrator gets the field.

Without a session the answer is 401. Asking does not count as using the application, so a start page that asks every minute
does not keep a forgotten session open.

**Reading it from another site.** A browser does not let the page of another site read the answer. The setting
`SUMMARY_ORIGIN` makes one exception: when a request comes from exactly that origin, this one address answers with
`Access-Control-Allow-Origin` and `Access-Control-Allow-Credentials`. This is why it is safe:

- It is for reading this one address. Nothing is allowed for other addresses, methods or headers, and the questions that a
  browser asks before a change get no permission.
- The answer has only numbers, the names that administrators gave to tokens, and the days when those end. It has no titles,
  names of people, email addresses or secrets, and no more than the person sees in the pages.
- The origin is compared as a whole. There are no patterns, and a wrong value stops the start.
- The session cookie is as before, `SameSite=Strict`. A browser sends it only when both applications are under the same
  domain, such as `workbench.example.com` and `audit.example.com`, and both are opened with https (or both without).

Whoever can change the pages of that origin can read these numbers of the people who visit it. Name only a site that you
trust.

## Everything else: a session

Sign in for a cookie, and send the header `X-Requested-With: security-audit-toolkit` with every request that changes
something. The header stops other web sites from using the session of a person.

```bash
base=http://localhost:8510/api/v1
curl --fail -c cookies -H 'X-Requested-With: security-audit-toolkit' -H 'Content-Type: application/json' \
  -d '{"email":"viewer@example.com","password":"demo-password-1234"}' $base/sign-in
curl --fail -b cookies $base/me                                              # your organisations
curl --fail -b cookies "$base/organizations/$ORG/risks?severity=critical&open=true"
curl --fail -b cookies -o report.pdf "$base/organizations/$ORG/reports/executive?format=pdf&language=en"
```

With two-step sign-in the first answer is `{"needsCode": true}`; send the same request again with `code`.

## Lists

`search`, `sort`, `descending`, `page` and `pageSize` (at most 200) work the same way in every long list, with the
filters of that list. The answer has `items`, `total`, `page` and `pageSize`.

## Errors

Errors follow RFC 9457, with a stable `code` and, for a form, the messages of its fields:

```json
{ "title": "This is required.", "status": 400, "code": "invalid", "fields": { "title": "This is required." } }
```

What is wrong in an imported file has a code of its own, and `values` tell where:

```json
{ "title": "Row 3: encrypted must be yes or no.", "status": 422, "code": "import_row_flag", "values": { "row": "3", "column": "encrypted" } }
```

Choose the text that you show by the `code`: `title` is always in English. The codes and their texts in both languages are
in [en.ts](../client/src/i18n/en.ts) and [fi.ts](../client/src/i18n/fi.ts), under `error.`.

| Status | Meaning |
|---|---|
| 400 | A value is wrong |
| 401 | Not signed in, or the token is wrong or has expired |
| 403 | The role does not allow this, or the header is missing |
| 404 | Not found, or in an organisation where you are not a member |
| 409 | The state does not allow this, or someone else changed the row (`changed`): read it again |
| 413, 415, 422 | The file is too large, of a wrong type, or its content has the fault that the `code` names |
| 429 | Too many attempts. Wait a minute |

In the audit log, a value that the pages translate is in braces: `Sofia Sample: {role.contributor}`. The titles of an
import's findings are written once, in the language of the organisation.

Rows that several people edit have a `rowVersion`. Send the one you read back with the change.
