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

An organisation can have a webhook, so nothing has to ask for news in turns. The format, the signature and the attempts are
in [webhooks.md](webhooks.md).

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
