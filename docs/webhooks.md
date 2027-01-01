# Webhooks

A webhook tells another application when something happens, and the receiver decides what to do with it:
[AI Workflow Toolkit](https://github.com/JSP-IT/ai-workflow-toolkit) can start a workflow, for example.

Nothing is sent until an organisation administrator adds a webhook in *Settings → Webhooks* and turns it on. An
organisation can have five, and each has its own name, address, secret, events and history. So one workflow can handle
the completed assessments, and another one the critical risks.

| Event | When |
|---|---|
| `assessment.completed` | An assessment is completed, also again after it was reopened |
| `risk.critical` | A risk becomes critical: when it is registered, changed or classified again. Also when a critical risk is open again: after it was closed or accepted, or when its acceptance ends. Closed and accepted risks send nothing |
| `webhook.test` | An administrator presses *Send a test* |

## Setting it up

1. In the receiver, make an address and a secret. In AI Workflow Toolkit, add a webhook trigger to a workflow: it shows both.
2. In *Settings → Webhooks*, give a name and the address, and paste the secret. If the receiver does not make secrets, leave the field
   empty: the application makes one and shows it once.
3. Choose the events, turn on *Send events*, save, and press *Send a test*.

A secret is at least 16 bytes in base64. It is stored encrypted and never shown again. When you change it, the waiting
events are signed with the new one.

**A receiver in your own network.** Only public addresses with https are allowed at first. The administrator of the server
names the other hosts in `OUTBOUND_PRIVATE_HOSTS`, separated with commas:

```bash
OUTBOUND_PRIVATE_HOSTS=workflows.internal,*.lan.example.com
```

A named host can also be used without https. The events then travel unencrypted, so do that only inside one computer or a
network of its own. In a container `localhost` is the container itself: connect two applications on the same computer with
a shared Docker network, and name the service of the receiver.

**With `compose.https.yaml`** the application has no way out of its networks. Add the third file, which gives it one:

```bash
docker compose -f compose.yaml -f compose.https.yaml -f compose.webhooks.yaml up -d --build --wait
```

## What is sent

A `POST` with JSON in the format `security-audit-event`, version 1:

```json
{
  "format": "security-audit-event",
  "version": 1,
  "event": "risk.critical",
  "id": "019ad91c-6d0a-7c3e-9a53-6f3c1d0c7b11",
  "occurredAt": "2026-12-01T09:00:00Z",
  "organization": { "id": "019ad8f0-1111-7000-8000-000000000001", "name": "Example Works Ltd" },
  "assessment": null,
  "risk": {
    "id": "019ad91c-6c00-7000-8000-000000000002",
    "number": 12,
    "title": "The database cannot be restored",
    "category": "Backups and recovery",
    "likelihood": 5,
    "impact": 5,
    "score": 25,
    "severity": "critical",
    "status": "open",
    "dueOn": "2026-12-31"
  },
  "report": null
}
```

- `assessment` has `id`, `title` and `status`. It is there only in `assessment.completed`, and `risk` only in
  `risk.critical`.
- `report` is the technical report of the assessment, the same JSON as in [reports](reports.md), in the language of the
  organisation. It is there only in `assessment.completed`, and only if the administrator has chosen it. It is **always
  redacted**, and so are the titles. An event over 1 MB goes without its report, and the history says so.
- Receivers must ignore fields that they do not know.

Redaction finds known patterns, not everything, and a report tells about the weak points of the organisation. Include it
only if the receiver may know them.

## Checking the signature

| Header | Value |
|---|---|
| `Webhook-Signature` | `v1=` and the signature in lowercase hexadecimal |
| `Webhook-Timestamp` | When this attempt was sent, in Unix seconds |
| `Webhook-Event` | The event |
| `Idempotency-Key` | The `id` of the event, the same in every attempt |
| `Webhook-Attempt` | 1, 2, 3… |

The signature is that of [webhook-delivery-kit](https://github.com/JSP-IT/webhook-delivery-kit)
(`TimestampedHmacSha256V1`): HMAC-SHA256, with the decoded secret as the key, over these five parts with a line break
(`\n`) between them. The body is exactly the bytes that arrived.

```text
v1
{Webhook-Timestamp}
{Idempotency-Key}
{Webhook-Event}
{body}
```

A receiver compares the signature in constant time, refuses a timestamp that is more than five minutes off, and skips a key
that it has already handled: the same event can come twice.

To test your own code, use the text `security-audit-toolkit-test-key!` in base64 as the secret. With the parts below the
signature is `v1=9ff32219c2c67ca2e92874b518c83d4d02611a928d8747835fc7183438e1de04`:

```text
v1
1796115600
0193f5a0-0000-7000-8000-000000000001
risk.critical
{"event":"risk.critical","title":"Pääsy"}
```

## Delivery

An event is saved together with the change that it tells about, and sent from the database within some seconds. A restart
loses nothing.

- **Any 2xx answer within 10 seconds** is a success. The body of the answer is not read.
- **No connection, a timeout, an untrusted certificate, or 408, 425, 429 or 5xx**: tried again after 1, 5 and 30 minutes and
  2, 6 and 12 hours, seven times in all. A longer `Retry-After` with 429 or 503 is respected up to 12 hours.
- **Any other answer** is final at once. Redirects are never followed.
- A final failure is written to the audit log. An administrator can send the event again from the history.
- After a failure the other events of the same webhook wait for the next round, so events may arrive in another order.
  `occurredAt` tells when each one happened. Another webhook does not wait.
- When two webhooks have chosen the same event, each gets it with an `id` of its own.
- The list of webhooks tells how many events failed for good in the last 7 days, and the history can be limited to them.
  Failed tests are in the history, but not in the number.

The content of an event is deleted when it has been delivered. The history, with the content of failed events, is kept for
30 days. Turning a webhook off stops the waiting events, and deleting it deletes them and the history.

## From another program

An organisation administrator can do the same with the API. These are the addresses under
`/api/v1/organizations/{organisation}`; [api.md](api.md) tells how to sign in.

| Request | Does |
|---|---|
| `GET /webhooks` | The webhooks, the oldest first, with `id`, `name` and `failedLately`. Never the secrets |
| `POST /webhooks` | Adds one. The answer has its `id`, and the `secret` only when the server made it |
| `PUT /webhooks/{id}` | Changes everything except the secret |
| `POST /webhooks/{id}/secret` | Changes the secret: `{"secret": "…"}`, or `{}` for a new one that the answer tells |
| `POST /webhooks/{id}/test` | Sends a test now |
| `GET /webhooks/{id}/deliveries?status=failed` | The history. `status` is `pending`, `delivered` or `failed` |
| `POST /webhooks/{id}/deliveries/{delivery}/retry` | Sends a failed event again |
| `DELETE /webhooks/{id}` | Deletes the webhook with its waiting events and history |

```json
{
  "name": "Critical risks",
  "url": "https://workflows.example.com/hooks/2",
  "enabled": true,
  "assessmentCompleted": false,
  "riskCritical": true,
  "includeReport": false
}
```

Add `secret` with the secret that the receiver gave. Without it the server makes one and tells it in the answer.

The address `/webhook` without an *s* is from the time when an organisation had only one. It works as before and means the
oldest webhook.

## How the server is protected

An administrator of one organisation must not be able to use the server to reach its own network. So the address is
checked when it is saved and again at every connection, after the name has been resolved, and the connection goes to the
very address that was checked. Private, local and reserved addresses are refused, also when only one of several is such.
The certificate is always checked, no proxy settings are used, and the history shows only the status of an answer.
