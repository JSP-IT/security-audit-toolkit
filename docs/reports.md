# Reports

| Report | Answers | Needs |
|---|---|---|
| **Executive summary** | How are we doing, what are the most serious risks and what is being done? | An assessment |
| **Technical assessment report** | How was each control assessed, on what grounds and with what evidence? | An assessment |
| **Remediation action plan** | Who does what, and when? | |
| **Historical comparison** | What has improved or worsened? | Two assessments |

Each is available as **PDF** for people, **CSV** for a spreadsheet and **JSON** for programs, in Finnish or English. The
content can be limited to chosen categories. Downloading a report is recorded in the audit log.

## What a report is not

Every report says it: this is the organisation's **internal assessment**. It is not a certification, an audit by an
accredited party or a statement that a law or standard is complied with.

A control can refer to a framework, such as *NIST CSF 2.0 PR.AA-01*. The reference helps in finding the related
requirement. A met control does not mean that the requirement is fulfilled, because the frameworks ask for more than one
control can show. The references can be left out of the technical report.

The references of the ready-made templates are the makers' own reading of the frameworks and have not been checked by the
organisations that publish them.

## How the result is counted

Met is 1, partly met ½ and not met 0, each multiplied by the weight of the control. The result is their share of the
greatest possible sum. Controls that are not applicable or not assessed are not in the calculation, and their number is
shown beside the result. A high result with many controls not assessed says little.

## Redaction

On by default. See [administration.md](administration.md#redaction). Names of people are shown, because the action plan
needs them. Read the report before giving it to others.

## The JSON form

`format` is `security-audit-report` and `version` is 1. New fields can appear within a version; a field that is removed or
changes its meaning gives a new version. The main parts:

| Field | Content |
|---|---|
| `kind`, `language`, `organization`, `generatedAt`, `generatedBy`, `redacted`, `notice` | The report itself |
| `assessment` | Title, scope, conclusions, result and every control with its evidence |
| `figures` | Numbers of risks, actions and evidence |
| `categories` | The result of each category |
| `risks` | Risks with their actions |
| `comparison` | The earlier assessment and the change of each control |
