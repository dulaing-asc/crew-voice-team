# Anonymity rules

Apply to every change. Anonymity is enforced structurally, not by policy.
Source: the "MVP architecture" diagram (newest), then `docs/architecture.md`
(interim draft) and the architecture review. Where they differ, the diagram
wins. Items marked *(carried over)* come from the older architecture doc and
are not contradicted by the diagram, but not restated there either.

## Identity

- **No employee ID is stored anywhere.** The only IDs in the database are HR
  staff IDs, in `audit.hr_action` (`hr_oid`, `hr_name`).
- The Identity module is stateless: it validates the Entra token and makes
  one-way keys. It has no tables, no schema, no `DbContext`.
- Employees are recognised only through one-way keys, HMAC with a different
  Key Vault secret per purpose, so no two keys can be compared:
  - `part_key` (per round) for participation. Unique per round.
  - `owner_key` for My voice (`feedback.owner_index`).
- Other modules get keys only through Identity's Contracts
  (`IParticipationKeys.ForRound`, `IOwnerKeys.Current`). They never see the
  employee's ID.
- A Contracts method must not take or return both an employee identity and
  content. Check this on every change to a `*.Contracts` project.
- Roles come from Entra app roles (Employee, HR, HR Admin) through
  `ICurrentUser`. The app does not assign roles.

## Survey answers

- Answers carry **no key and no timestamp**. They are written to
  `responses.response_staging` and shuffled into `responses.response` at
  round close.
- Participation (`part_key`, unique per round) is stored with the encrypted
  answer in one transaction, and **deleted when the round closes**.
- Results are released only after close, and only if n ≥ 7
  (`responses.round_result`). Keep the threshold in one named constant.
- Filters must not be combinable to isolate fewer people than the
  threshold (differencing). Add a test for overlapping cohorts.
- HR never sees who answered or who didn't.

## Feedback

- `feedback.item` has **no author column**. My voice finds your items through
  `owner_index` (`owner_key`, encrypted item IDs).
- Dates only (`sent_on`, `replied_on`, `hr_opened_on`), no timestamps, for
  employee data.
- Item and reply bodies are encrypted. One reply per item.

## HR audit log

- `audit.hr_action` is append-only and HR-staff only: who did what, when.
  Written through `IAuditLog.Record(action, target)` in the same transaction
  as the action. Never employee data in `target` or anywhere in the log.
- HR Admin can read the audit log. Nobody can edit or delete rows.

## Endpoints

- Every request carries an Entra token. `/api/hr/*` needs HR, `/api/admin/*`
  needs HR Admin. Check roles on the server, never only in the portal.
- No endpoint accepts or returns another employee's identity.
- URLs carry no personal IDs and no encoded IDs.
- Error responses (`ProblemDetails`) must not echo request content.
- The older anonymous endpoint group (`/api/conversations/*` rejecting any
  `Authorization` header) is not in the new diagrams. Treat all endpoints as
  authenticated until the team says otherwise.

## Crypto and secrets

- Encrypt answers, feedback and replies. Use the shared crypto helpers in
  BuildingBlocks, never roll your own. *(carried over)* Envelope encryption:
  AES-256-GCM, a DEK per batch or thread, a KEK per module in Key Vault, an
  HMAC over the blob, payload length-padded before encryption.
- Keys and HMAC secrets live in Key Vault, read by the app's Managed
  Identity. No secrets in code, config or logs.
- Separate database credentials per module. Never use the admin login in app
  config.

## Logging and telemetry

- Application Insights gets errors only, scrubbed: no IPs, IDs or content.
- No request or response bodies, no headers, no SQL text on dependency
  telemetry.
- Never use `EnableSensitiveDataLogging` *(carried over: CI greps for it)*.
- Do not log exception messages that may carry content.
- Reminder checks (after MVP) run in memory. Nothing stored or logged. Teams
  messages are the same for everyone and never say who hasn't answered.
- Job arguments and notifications never carry content.

## Process

- Test data is synthetic. Never paste real names, answers or feedback text.
- Not in MVP: email, the Teams bot, Report a concern. Don't build them
  without a spec.
- Add the `privacy-review` label when a change touches: keys or crypto,
  logging or telemetry, a `*.Contracts` project, audit logging, job
  arguments, or the Responses or Feedback modules.
