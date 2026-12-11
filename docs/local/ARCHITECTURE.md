# Crew Voice — Architecture

Draft for review. The anonymity design is release-blocking and needs PR-08
sign-off (Ashanka, Yusra) before go-live.

![Crew Voice architecture](crew-voice-architecture.png)

Crew Voice is a **modular monolith**: one React SPA and one .NET API,
deployed as **one Azure App Service app on one host**, backed by **one
PostgreSQL database** with a schema per module. Modules talk to each other
by **in-process method calls** through small Contracts interfaces.

## Stack

| Area | Choice |
|---|---|
| Backend | .NET 11, Clean Architecture per module, REST |
| ORM / migrations | EF Core (one `DbContext` and migration set per module) |
| Frontend | React + TypeScript, single SPA, served from the same app |
| AuthN | Microsoft Entra ID (MSAL, Bearer tokens — no auth cookies) |
| Database | Azure Database for PostgreSQL — Flexible Server |
| Background work | Hosted hangFire inside the same App Service app |
| Notifications | In-app, Teams |
| Reporting | SQL aggregation APIs + portal charts |
| Observability | One Application Insights resource + OpenTelemetry, minimal logging |
| Secrets | Azure Key Vault + Managed Identity |
| CI/CD | GitHub Actions |
| IaC | Bicep (+ Terraform `azuread` for Entra objects — see §8) |
| Tracking | GitHub Projects |

## 1. Modules

| Module | Owns | Schema | Never holds |
|---|---|---|---|
| **Users** | Eligibility, HR directory, who responded to which survey | `users` | What anyone answered or said |
| **Surveys** | Survey definitions, question packs, schedules, status | `surveys` | Any `oid`, any response |
| **Responses** | Submitted answers (encrypted), batches, aggregates | `responses` | Any `oid` |
| **Conversations** | Anonymous 1:1 threads with HR, HR inbox | `conversations` | Employee `oid` |

### 1.1 Solution layout

```
src/
  Host/                         one app: SPA static files, API endpoints, DI wiring, hosted jobs
  BuildingBlocks/               cross-cutting concerns (§1.3)
  Modules/
    Users/
      Users.Contracts/          public interfaces other modules may call
      Users.Api/                endpoints
      Users.Application/        use cases
      Users.Domain/             entities, rules
      Users.Infrastructure/     UsersDbContext (schema "users"), repositories
    Surveys/        (same five projects)
    Responses/      (same five projects)
    Conversations/  (same five projects)
web/                            React + TypeScript SPA (built into Host/wwwroot)
```

Reference rules, checked by NetArchTest in CI:

- A module may reference another module's **`Contracts` project only** —
  never its Application, Domain or Infrastructure.
- Every module may reference `BuildingBlocks`; `BuildingBlocks` references
  no module.
- No `DbContext` maps tables from another module's schema.

### 1.2 Module communication (method calls)

Calls are plain C# interface calls inside the same process. The Contracts
interface is implemented inside the owning module and registered in DI.

| # | Caller → callee | Method | Why |
|---|---|---|---|
| ① | Responses → Users | `IParticipation.TryRecordAsync(surveyId)` | Record that the caller responded and block a second response. Users reads the caller from `ICurrentUser` itself, so **Responses never sees the `oid`**. |
| ② | Responses → Surveys | `ISurveyCatalog.GetOpenSurveyAsync(surveyId)` | Check the survey is open and load its question set |
| ③ | Users → Surveys | `ISurveyCatalog.GetLastClosedAsync(n)` | Non-respondent report over the last N closed surveys |
| ④ | Conversations → Users | `IHrDirectory.GetAsync(hrOid)` | HR names and roles for the inbox — never employee identity |

Rule for every Contracts interface: **no method takes or returns both an
identity (`oid`) and response or message content.** Reviewed on every PR
that touches a `*.Contracts` project.

### 1.3 Cross-cutting building blocks

| Concern | What it provides |
|---|---|
| Auth | Entra JWT validation, app-role policies, `ICurrentUser` |
| Anonymity guard | Endpoint filter for the anonymous group: rejects any `Authorization` header, strips cookies |
| Crypto | `EnvelopeCipher` (envelope encryption) and HMAC blind-index helpers |
| Validation & errors | Request validation, `ProblemDetails` error responses |
| Logging | OpenTelemetry setup, identifier-scrubbing processor, `Warning`+ in prod |
| Notifications | Teams / email senders — audience-wide, never message content |
| Background jobs | Hosted-service base with a Postgres advisory lock so each job runs once |
| Clock & IDs | Date-only timestamps for anonymous data, UUIDv4 generation |

## 2. Request flow

One host serves everything: the SPA at `/`, the API at `/api`. The SPA has
two HTTP clients:

- **MSAL client** — attaches the Entra Bearer token; used for authenticated
  routes.
- **Anonymous client** — no token, `credentials: 'omit'`, no telemetry SDK;
  used only for `/api/conversations/*`.

The API has two endpoint groups, with resource-based routes:

| Group | Routes | Guard |
|---|---|---|
| Authenticated | `/api/me`, `/api/users/non-respondents`, `/api/surveys`, `/api/surveys/{id}/responses`, `/api/surveys/{id}/results`, `/api/cases` | Entra JWT, app roles, resource checks |
| Anonymous | `/api/conversations`, `/api/conversations/session`, `/api/conversations/current`, `/api/conversations/current/messages` | Anonymity guard (rejects tokens) |

**Survey submission** is authenticated, because eligibility, one response
per person and the non-respondent report all need to know who submitted.
The identity stops at the Users module:

1. `POST /api/surveys/{id}/responses` reaches the Responses module.
2. Responses calls ② to validate the survey, then ① to record
   participation. Users reads the caller and writes `users.survey_respondents`.
3. Responses encrypts the answers and puts them in an in-memory buffer —
   no `oid` is passed in or stored.
4. The batch job (§4) writes buffered responses later, shuffled, in one
   transaction.

**Anonymous thread** flow: the employee creates a thread with no token and
receives a random access code once. Later visits send the code in a POST
body to `/api/conversations/session` and get a short-lived thread session
token held in memory by the SPA. No Entra identity is involved at any step.

Hosting settings that make one host safe for both groups: the API sets no
cookies, App Service ARR affinity is off, and App Service HTTP logs are off.

## 3. Data layer

One Postgres role per module, with grants on its own schema only; each
module's `DbContext` uses its own connection string. No cross-schema
navigation properties or joins, and no `EnableSensitiveDataLogging`
anywhere (CI greps for it).

### 3.1 Database structure (4 schemas, full DDL in `crew_voice_schema.sql`)

```
users                       surveys          responses                 conversations
├─ employee_directory       └─ survey        ├─ response_batch         ├─ thread
├─ hr_directory                              ├─ survey_response (enc.) ├─ thread_access
├─ eligibility_audience                      ├─ cohort_insight         ├─ thread_participant
├─ survey_respondents *                      └─ non_response_rate      ├─ thread_message (enc.)
└─ engagement_nudge_queue                                              └─ hr_audit_log
```

- `users.*` is the only schema allowed to hold an employee's Entra `oid`.
- `surveys.*`, `responses.*` and `conversations.*` never hold an employee
  `oid` — no column, no FK. `conversations.*` holds HR `oid`s only
  (`assigned_hr_oid`, audit log), on purpose: HR actions are accountable.
- `*` `survey_respondents`: the one deliberate exception (who responded to
  which survey, by name) — needed for the non-response feature, isolated
  so it can never join to `responses.survey_response`.
- `thread_participant`/`thread_message` link employees only via a blind
  HMAC key (`participant_key`, `thread_link`) — see §3.3.
- No cross-schema foreign keys anywhere; IDs that point into another
  schema are plain `uuid` columns, checked in application code.

### 3.2 Encryption

Envelope encryption (`EnvelopeEncryption.cs`), one KEK per module in Key
Vault:

- **DEK**: random AES-256 key, one per batch (`survey_response`) or per
  thread (`thread_message`). Encrypts the data with AES-256-GCM.
- **KEK**: RSA-3072 in Key Vault (`crewvoice-responses-kek`,
  `crewvoice-conversations-kek`). Public key wraps the DEK locally (no Key
  Vault call to encrypt); private key unwraps only inside Key Vault.
- Wrapped DEK is stored **inside** the same blob as the ciphertext, so each
  row is self-describing: `[key id | wrapped DEK | nonce | tag |
  ciphertext | HMAC]`.
- A separate app-held HMAC key signs the whole blob, so a DBA with the
  public KEK still can't forge a valid row.
- Payload is length-padded before encryption so answer length doesn't leak
  which option was picked.

### 3.3 Hashing / blind indexes

One rule everywhere: `key = HMAC(K_purpose, purpose ‖ subject_id ‖ scope_id)`
— a different key per purpose, so no two hashed columns are ever
comparable to each other.

| Use | Formula |
|---|---|
| Survey participation | `HMAC(K_part, survey_id ‖ oid)` |
| Thread access code | `HMAC(pepper, code)` |
| Thread author (identified) | `HMAC(K_author, thread_id ‖ oid)` |
| HR author | `HMAC(K_admin, thread_id ‖ admin_oid)` |
| Message-to-thread link | `HMAC(K_link, thread_id)` — a blind index, not a FK |

Anonymous employees get a random `participant_key` (no hash, nothing to
reverse).

### 3.4 Identity obfuscation in URLs

No encoded/encrypted IDs in URLs — removed or randomized instead:

- Employee pages carry no personal ID (`/feedback`, `/surveys/{surveyId}`).
- The access code goes in a POST body, never the URL; it is exchanged for a
  short-lived in-memory session token.
- HR pages and `/api/cases/{caseRef}` use a random `case_ref` (`CV-8R2D`),
  never the thread's real ID.
- Any link that must carry something is single-use, expires in minutes,
  and is swapped for a session immediately.

## 4. Background work

Hosted services inside the same App Service app. The response buffer lives
in the API process, so the flush job must run in that process too.

| Job | Schedule | Does |
|---|---|---|
| `ResponseBatchFlushJob` | 30–60 min | Shuffle + batch-insert responses and employee messages, compute cohort aggregates |
| `SurveyRespondentsPurgeJob` | daily | Purge old `survey_respondents` rows |
| `EngagementNudgeJob` | daily | Compute nudge queue, send reminders |
| `KeyRotationJob` | on rotation | Re-encrypt blobs under the new key version |

Run one instance for the MVP. If the app scales out, each instance flushes
its own buffer, and the scheduled jobs take a Postgres advisory lock so
only one instance runs them.

## 5. AuthN

- App roles: `Employee` (default), `CrewVoice.HR`, `CrewVoice.HRAdmin`.
- Resource checks in the API: a case owner can only act on assigned
  threads; the results endpoint rejects any cohort below the size
  threshold.
- The anonymous group returns 400 if an `Authorization` header is present.

## 6. Observability

Single App Insights resource, minimal logging by design:

- Log level `Warning`+ in prod (no per-request info logs).
- No request/response body or header capture; no SQL text on dependency
  telemetry.
- Keep App Insights' default IP masking; App Service HTTP logs off.
- No App Insights JS SDK on anonymous pages (it is lazy-loaded only with
  authenticated routes).
- One global OTel processor strips IP, user id/`oid`, and any field
  matching `%oid%`/`%email%`/`%code%` before export.
- CI runs an end-to-end anonymous-flow test, then checks App Insights for
  leaked identifiers.

## 7. Secrets

- One Key Vault; the app's managed identity reads it.
- Separate keys per purpose: one KEK per encrypting module, separate HMAC
  keys and pepper (§3.3).
- Separate Postgres credentials per module role (§3).
- One app means one process, so these are guards against mistakes, not a
  wall between modules — the module reference rules (§1.1) do the rest.
- No humans have `unwrapKey`/`get` in prod.

## 8. IaC / CI-CD

- Bicep for everything except Entra app registrations/roles (no native
  Bicep support) — use the Graph Bicep extension or a narrow Terraform
  `azuread` stack for just those objects.
- Bicep sets `clientAffinityEnabled: false` and leaves App Service HTTP
  logging off.
- GitHub Actions: plan/apply with approval gates, EF migrations per module,
  NetArchTest module rules, a required privacy e2e suite, deploy via slots.
- GitHub Projects tracks PR-01..10 / CV-01..16 as issues.

## 9. Reporting/exports

- Portal + exports read only `cohort_insight` / `non_response_rate`.

## 10. Known residual risks

- Network/VPN logs correlating access times.
- Someone with live key access during a quiet batch window.
- During a survey submission request the process briefly holds both the
  caller's identity and the answers in memory; nothing links them once
  stored. Blind-signature tokens (a later iteration) would remove this.
- Self-identifying free text (PR-06) — UI warning only, not solved in code.
- `survey_respondents` (Level B) is a deliberate, disclosed exception to
  anonymity — isolated from response content but not itself anonymous.

## Appendix A — how separating respondent from response gives anonymity

Two tables, two schemas, and they never meet:

| | `users.survey_respondents` | `responses.survey_response` |
|---|---|---|
| Answers | "Did this person respond?" | "What did someone answer?" |
| Columns | `oid`, `survey_id`, `responded_on` | `id`, `batch_id`, `payload` (encrypted) |
| Contains an `oid`? | Yes | No — never, no column for it |
| Foreign key between them? | None, in either direction | None |
| Written | Immediately, when the employee submits | Later, by a batch job (§4), with others shuffled in |
| Same transaction as the other table? | Never | Never |

Example: three employees submit to the same survey.

```
users.survey_respondents                   responses.survey_response
oid=alice, survey=S1, responded_on=2026-11-29    id=r1, batch=B7, payload=<enc>
oid=bob,   survey=S1, responded_on=2026-11-29    id=r2, batch=B7, payload=<enc>
oid=carol, survey=S1, responded_on=2026-11-29    id=r3, batch=B7, payload=<enc>
```

There is no column, index, or timestamp precision that says "`r2` is
Bob's". `batch_id` groups responses with everyone else released in the
same 30–60 minute window, shuffled — not with the order they were
submitted in. A database admin with full read access to both tables can
confirm that three people responded and that three responses exist, and
nothing more.

This is deliberately weaker in one place only: `users.survey_respondents`
itself *does* name who responded (needed for the non-response feature).
What it can never do is connect a name to *what was said* — that gap is
what the schema boundary, the missing foreign key, and the batch job
together guarantee.

## Appendix A2 — how anonymity works in 1:1 threads

Same philosophy as survey responses, but the anonymous side goes one step
further: for an anonymous employee, there's no `oid` to separate out in
the first place — nothing is ever derived from who they are.

| Table | Holds | Identity link |
|---|---|---|
| `thread` | `case_ref`, status, HR assignment | None for the employee. `assigned_hr_oid` names the HR person, on purpose — they're accountable. |
| `thread_access` | `verifier` (HMAC of the access code) | None — the code is random, not computed from anything about the employee |
| `thread_participant` | `participant_key` | Anonymous: random, generated on open. Identified: `HMAC(thread_id ‖ oid)` only if the employee chose to be named |
| `thread_message` | encrypted body, `thread_link` (blind HMAC of thread_id) | None — not even a plain `thread_id` |

Why this holds up:

- **The access code is the employee's only identity, and the system never
  learns who holds it.** Compare to the survey case, where the system
  does know the `oid` and keeps it structurally apart. Here, for an
  anonymous thread, the `oid` is never collected at all — there's nothing
  for a DBA, or even the app, to reconstruct.
- **`thread_message` doesn't even reference `thread.id` directly** — it
  uses `thread_link`, a one-way hash of it. Someone can see "12 messages
  exist for some thread" without being able to tell which `case_ref` or
  HR assignment they belong to.
- **HR's side is deliberately the opposite.** `assigned_hr_oid` and the
  audit log are plain and attributable — anonymity protects the employee,
  not HR actions.
- If an employee chooses to reveal who they are mid-conversation, that's
  content in the encrypted message body, not a structural change — the
  table layout doesn't shift to "identified" automatically.

## Appendix B — table separation philosophy (by schema)

| Schema | Knows | Never knows |
|---|---|---|
| `users` | Who an employee is, who's eligible, who responded to what | What anyone answered or said |
| `surveys` | What was asked, scheduling, status | Who answered, what was answered |
| `responses` | What was answered, aggregated results | Who answered |
| `conversations` | A thread exists, has messages, has a status | Who the employee is (unless they choose to say) |

Three rules enforced across all tables, not per table:

1. **An employee `oid` only ever lives in `users`.** The other three
   schemas identify employees, when they must, only through a one-way HMAC
   (a blind index) or a random value — never the `oid` itself. (HR `oid`s
   in `conversations` are the accountable exception.)
2. **No foreign keys cross schemas.** Any link between "who" and "what"
   has to be made in application code, deliberately, not by a join anyone
   can run.
3. **Writes that must stay unlinkable happen at different times, batched
   and shuffled** — so even without a foreign key, insertion order or
   timestamp precision can't recreate the link.

`users.survey_respondents` is the one named exception: it deliberately
keeps rule 1 (needed for the non-response feature) but still fully
respects rules 2 and 3 against the response content tables.
