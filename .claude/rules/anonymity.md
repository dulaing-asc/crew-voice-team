# Anonymity rules

Apply to every change. Anonymity is enforced structurally, not by policy.
Source: `docs/local/ARCHITECTURE.md` (§1.2, §2, §3, §6, §7) and the
architecture review. Where they differ, the review is newer.

## Identity

- An **employee** `oid` exists only in the `users` schema and `Users.*`
  projects. Surveys, Responses and Conversations never hold it: no column, no
  foreign key, no log, no URL, no telemetry.
- Other schemas identify an employee only through a one-way HMAC (blind
  index) or a random value. Key formula:
  `HMAC(K_purpose, purpose ‖ subject_id ‖ scope_id)`, with a different key
  per purpose so no two hashed columns can be compared.
- Exceptions, both deliberate:
  - `conversations.*` holds **HR** `oid`s (`assigned_hr_oid`, audit log) so HR
    actions are accountable. Never an employee's.
  - `users.survey_respondents` records who responded to which survey. It must
    never join to `responses.survey_response`.
- A Contracts method must not take or return both an identity and response or
  message content. Check this on every change to a `*.Contracts` project.
- Responses never receives the `oid`. Users reads the caller itself through
  `ICurrentUser` (`IParticipation.TryRecordAsync(surveyId)`).
- Do not hold identity and answers together in one object, and do not write
  participation and the response in the same request or transaction.

## Endpoints

- Two groups. **Anonymous**: only `/api/conversations/*`. It sits behind the
  anonymity guard: reject any `Authorization` header (400), strip cookies,
  no telemetry SDK on the client.
- **Survey submission is authenticated** (eligibility and one response per
  person need identity). Identity stops at the Users module. Recheck this if
  the review's blocker 2 changes who can post anonymously.
- The API sets no cookies. App Service ARR affinity and HTTP logs stay off.
- URLs carry no personal IDs. Use random `case_ref` values (for example
  `CV-8R2D`), never real IDs or encoded IDs. The thread access code goes in a
  POST body, never a URL. Any link that must carry something is single-use
  and expires in minutes.
- Error responses (`ProblemDetails`) must not echo request content.

## Data and crypto

- Response and message content is envelope-encrypted with `EnvelopeCipher`
  from BuildingBlocks. Never roll your own crypto. Design: AES-256-GCM, a
  random DEK per batch or thread, a KEK per module in Key Vault, an HMAC over
  the whole blob, payload length-padded before encryption.
- Anonymous data uses date-only timestamps and random UUIDv4 identifiers.
- Writes that must stay unlinkable are batched and shuffled. Do not write
  response rows with per-row timestamps or in submission order.
- Separate database credentials per module role. Never use the admin login
  in app config.
- Exports and portal pages read only `cohort_insight` and
  `non_response_rate`.

## Suppression

- Results below the cohort-size threshold are suppressed. The threshold value
  is not final in the docs (the guidelines use 7 as an example); read it from
  configuration, never hard-code it.
- Filters must not be combinable to isolate fewer people than the threshold
  (differencing attacks). Add a test for overlapping cohorts.

## Logging and telemetry

- `Warning` and above in production. No request or response bodies, no
  headers, no SQL text on dependency telemetry.
- Never use `EnableSensitiveDataLogging` (CI greps for it).
- No identifiers in logs. Do not log exception messages that may carry
  content.
- The OpenTelemetry scrubbing processor strips IP, user id, `oid` and any
  field matching `%oid%`, `%email%`, `%code%` before export. Keep App
  Insights IP masking on. No App Insights JS SDK on anonymous pages.
- Background job arguments and notifications (Teams, email) never carry
  content. Notifications are audience-wide.

## Process

- Test data is synthetic. Never paste real names, answers or thread text.
- Self-identifying free text (PR-06) is only a UI warning today. It is not
  solved in code, so do not claim it is.
- Add the `privacy-review` label when a change touches: anonymous endpoints,
  crypto, logging or telemetry, job arguments, a `*.Contracts` project, or the
  Responses or Conversations modules.
