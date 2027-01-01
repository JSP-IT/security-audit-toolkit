# Corrective actions as a file

The people who do the work may use another application. Open actions can be taken there as a file. Two applications read it:

- [Business Checklists](https://github.com/JSP-IT/business-checklists) (in Finnish *Tarkistuslistat*) makes each action a task
  of a checklist. It suits small corrections that somebody does and ticks off.
- [Project Management](https://github.com/JSP-IT/project-management) (in Finnish *Projektinhallinta*) makes a planned project
  with a task for each action. It suits larger work, with several people, milestones, hours or a budget.

**Nothing is connected**: a person saves the file here and opens it in the other application. What happens there does not
change anything here, so mark the action done here too. Neither application is needed for using this one. They do not know of
each other, so take each action to only one of them.

## Saving the file

Choose **Take to another application** in *Actions*, or in the list of actions on the page of a risk. In *Actions* the
filters of the list decide what is offered. The dialog shows the actions as they will be in the file. Choose the ones you
want and save.

- Only open actions of open risks are offered. Actions that are done or verified are not, and neither are those of risks
  that are accepted, closed or waiting for verification.
- The rule is the same as in editing: auditors and administrators can take all of them, contributors those of the risks that
  they own or reported, and viewers none.
- One file has at most 200 actions and 1 MB. The dialog tells when there are more than it shows.
- If one chosen action does not fit the [limits](#limits), no file is made, and the page tells which action it is. Nothing is
  left out silently.
- Each time is in the history of the risk and in the audit log.

## What is in it

```json
{
  "format": "business-suite/corrective-actions",
  "version": 1,
  "source": "security-audit-toolkit",
  "exportedAt": "2027-01-15T09:30:00Z",
  "actions": [
    {
      "id": "019b8a10-4c1e-7d52-9a3b-5f6e7d8c9b0a",
      "title": "Repair the backup job",
      "instructions": "Give the job enough space, then repeat the restore test.",
      "dueOn": "2027-02-01",
      "severity": "critical",
      "risk": { "number": 12, "title": "The database cannot be restored" },
      "url": "https://audit.example.com/o/019b8a0f-…/risks/019b8a10-…"
    }
  ]
}
```

| Field | Meaning |
|---|---|
| `format`, `version` | Refuse a file whose format or version you do not know |
| `exportedAt` | When the file was saved, in UTC |
| `id` | Stays the same when the action is saved again, so the receiver can notice that it has it already |
| `instructions` | Plain text with line breaks. Can be empty |
| `dueOn` | A day without a time, or `null` |
| `severity` | `critical`, `high`, `medium` or `low`: the severity of the risk |
| `risk` | The number and the title of the risk. Numbers are counted in each organisation separately |
| `url` | The page of the risk, for people who can sign in here. `null` if [`PUBLIC_URL`](installation.md#all-settings) is not set |

**People are not in the file**: no assignee, owner or writer. In the texts the application replaces what it replaces in
[reports](reports.md) too: email and IP addresses, identity codes, account numbers, keys and passwords, and the words that
the organisation lists itself. It finds known patterns only, so a name that somebody has written in the instructions stays
there. Read the texts before you save.

The file tells about weak points that have not been repaired. Keep it as carefully as a report, and delete it when the other
application has it.

## Limits

The other application refuses the whole file if one action breaks its rules, so this application does not make such a file.
The rules are the same in
[Business Checklists](https://github.com/JSP-IT/business-checklists/blob/main/docs/corrective-actions.md) and
[Project Management](https://github.com/JSP-IT/project-management/blob/main/docs/corrective-actions.md):

- 1–200 actions and at most 1 MB
- titles of 1–300 characters on one line, and instructions of at most 8000 characters. A text that fits here can be too long
  in the file, because *[redacted email]* can be longer than what it replaces
- no control characters, except line breaks and tabs in the instructions
- `severity` is one of the four, `risk.number` is at least 1, and `url` has at most 500 characters

## From a program

`GET /api/v1/organizations/{org}/actions/export` lists what the person can take, with the filters `search`, `status`,
`assigneeId`, `overdue` and `riskId`. `POST` to the same address with `{"ids": ["…"]}` answers with the file. Both need the
session of a person: see [API](api.md#everything-else-a-session).
