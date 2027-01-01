# Import formats

An import reads a file that you already have. Nothing is scanned or collected. In the pages you see the content and the
findings before anything is saved; then the original file becomes evidence, and the findings wait for a decision: make a
risk, or dismiss.

Every format has a version. **An unknown version is refused**, never guessed. The limits are 10 MB, 5000 findings and a
JSON depth of 64. The examples of this page are in [`examples/imports`](../examples/imports).

| Format | From | Versions | Category |
|---|---|---|---|
| `configuration-baseline` | [configuration-baseline](https://github.com/JSP-IT/configuration-baseline), JSON report | The format has no version number | Endpoint security |
| `data-retention-auditor` | [data-retention-auditor](https://github.com/JSP-IT/data-retention-auditor), JSON report | `reportVersion` 1.0 | Data retention |
| `restore-evidence` | [restore-evidence](https://github.com/JSP-IT/restore-evidence), JSON report | `report_schema_version` 1 | Backup and recovery |
| `sbom-release-diff` | [sbom-release-diff](https://github.com/JSP-IT/sbom-release-diff), JSON report | `report_version` 1 | Software supply chain |
| `document-privacy-summary` | [Document Privacy Studio](https://github.com/JSP-IT/document-privacy-studio), privacy summary | `version` 1 | Data retention |
| `redaction-summary` | [Local Redact Studio](https://github.com/JSP-IT/local-redact-studio), redaction summary | `version` 1 | Data retention |
| `asset-inventory-csv` | A spreadsheet or an inventory system | `asset_v1` | Several |
| `findings-json` | Your own script | `version` 1 | Any |

None of the tools is needed to use this application, and the application does not run them.

## Reports of the tools

| Tool | Becomes a finding |
|---|---|
| configuration-baseline | A required setting is missing or differs (high), or is not in the baseline (medium). The report never shows values |
| data-retention-auditor | A record is kept over its retention period (medium, over a year high), or its retention could not be decided (low) |
| restore-evidence | A check or a supplied result failed (high) or was not performed (low) |
| sbom-release-diff | The policy of the release was violated (high), a component could not be matched or its licence changed (medium), a component was added, updated or removed (low) |

The configuration-baseline report names neither itself nor a version, so it is recognised from its exact fields. If the
tool changes them, the import says so.

## Summaries of the desktop programs

Two programs that people use on their own computers can save a small summary for this application. A person brings the
file here: the programs are not connected to anything.

**`document-privacy-summary`** tells which checks of a document found something, with the rules and their counts. It has
no names, values, file name or checksum of the document.

- Each check that found something is **one finding**, with its rules and counts in the details.
- The program gives no severities. This application uses one rule: `hidden_content`, `tracked_changes`, `comments`,
  `macros`, `embedded_objects` and `external_references` are **medium**, because a reader can find more in them than the
  writer meant. `people`, `properties` and `archive` are **low**. A check that this version does not know is medium.
- Checks that were made only in part, not at all, or that the file does not mention are listed in the preview and in the
  import, and the outcome is then never *No remarks*. So is what the program never looks at, such as the visible text.
- **The full inspection report of the same program is refused.** It has names and values of the document, and an import
  keeps the original file as evidence. Export the privacy summary instead.

**`redaction-summary`** tells how many things were hidden in a text or a picture, and by which rules, but not what they
were. **It is supporting evidence of how the file was handled. It does not prove that everything sensitive was found or
removed.** When all went well there are no findings. Otherwise:

| In the summary | Finding |
|---|---|
| `review.confirmed` is false: nobody confirmed the redactions | Medium |
| `output.verified` is false: the redacted copy was not verified | Medium |
| `output.remainingValues` is over 0: hidden values are still in the copy | Medium |
| `output.timedOutSearches` is over 0: a search did not finish | Low |
| `output.metadataRemoved` is false, and the file is not a text | Low |

The last three can be missing. The import then says that the program did not tell them.

## Asset inventory (CSV)

The first column header is `asset_v1`: it names the format and its version, and the column has the name of the device or
system. The other columns are optional and in any order. Commas and semicolons both work, and so do quotes.

```csv
asset_v1,type,owner,system,supported_until,last_updated,encrypted,backup,mfa,admin_users
LAPTOP-02,laptop,Sales,Windows 10,2025-10-14,2026-06-02,no,yes,yes,2
```

| Column | Value | Finding |
|---|---|---|
| `type`, `owner`, `system` | Text | |
| `supported_until` | `2026-12-31` | The support has ended (high) or ends within 180 days (medium) |
| `last_updated` | `2026-12-31` | Over 60 days ago (medium) |
| `encrypted`, `backup`, `mfa` | `yes` or `no` | `no` (high) |
| `admin_users` | A number | More than 3 (medium) |

An empty value means "not known" and gives no finding.

## Your own findings (JSON)

For any other tool or script. `title` and `findings` are required, and `severity` and `title` in each finding.

```json
{
  "format": "security-audit-findings",
  "version": 1,
  "title": "Monthly review of cloud settings",
  "source": "Example script",
  "date": "2026-12-01",
  "findings": [
    {
      "severity": "high",
      "code": "LEGACY_AUTH",
      "title": "Legacy sign-in protocols are allowed",
      "detail": "The tenant setting allows sign-in without the second step.",
      "category": "mfa"
    }
  ]
}
```

`severity` is `low`, `medium`, `high` or `critical`. `category` is the key of a category: `iam`, `mfa`,
`backup-recovery`, `update-management`, `endpoint-security`, `data-retention`, `encryption`, `admin-privileges`,
`logging-monitoring`, `incident-response`, `supply-chain`, `business-continuity` or `awareness`.

## Templates

A template can be exported to a file and imported into another organisation. The format is `security-audit-template`,
version 1, and the ready-made templates are in [`examples/templates`](../examples/templates) in both languages. Categories
that the organisation does not have are created.
