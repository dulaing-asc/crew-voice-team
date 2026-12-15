# Crew Voice — Architecture (interim draft)

> **Status: Interim draft. This document will be superseded by the approved Technical Design Document. Unresolved architectural decisions are subject to tech lead approval.**

This is the version-controlled copy of the architecture while the Technical
Design Document (TDD) is written. It replaces the earlier draft that was kept
outside the repository. It follows the two MVP architecture diagrams (Final
Architecture, and MVP architecture) and the rules in `CLAUDE.md` and
`.claude/rules/`. Where the two diagrams disagree, this document says which
one it follows, or marks the point as open.

The anonymity design is release-blocking and needs PR-08 sign-off (Ashanka,
Yusra) before go-live.

## Decisions

Four decisions were open in the first version of this draft (OD-1 to OD-4).
The team answered all four in PR #12 (recorded in `CLAUDE.md` "Decisions").
One new point is open: who creates the audit table (OD-5, a proposal). Details
are in [§11](#11-decisions-and-open-points).

| ID | Decision | Status | Answer |
|---|---|---|---|
| **OD-1** | .NET version | Decided | .NET 11. Every `.csproj` targets `net11.0` |
| **OD-2** | Background jobs | Decided | Hangfire with PostgreSQL storage, in its own `hangfire` schema and logins. Job arguments carry IDs only |
| **OD-3** | Audit write | Decided | `IAuditLog.Record` inserts into `audit.hr_action` with plain SQL on the module's own connection and transaction. Module logins have INSERT-only on it. HR Admin reads through a separate SELECT-only `audit_app` login |
| **OD-4** | Entra app role values | Decided | `Employee`, `CrewVoice.HR`, `CrewVoice.HRAdmin`. HR Admin has everything HR has, plus the read-only audit log |
| **OD-5** | Who creates `audit.hr_action`, its trigger and grants | **Open (proposal)** | Needs tech lead approval. See §11.2 |

## Stack

| Area | Choice |
|---|---|
| Backend | ASP.NET Core on .NET 11, modular monolith, Clean Architecture per module, REST |
| ORM / migrations | EF Core on PostgreSQL. One `DbContext` and one migration set per data module. Migrations run in the deploy pipeline (§3.5) |
| Frontend | One React + TypeScript project with two portals: Employee and HR |
| AuthN / AuthZ | Microsoft Entra ID, bearer tokens (no auth cookies), app roles Employee, HR, HR Admin |
| Database | Azure Database for PostgreSQL, Flexible Server. One schema per module, each with an owner login (migrations) and an app login (runtime) |
| Background work | Open rounds and close rounds, run by Hangfire (Hangfire.PostgreSql) |
| Notifications | None in the MVP. Teams reminders come after the MVP (§5) |
| Reporting | Results per round, shown only when n ≥ 7 |
| Observability | Application Insights + OpenTelemetry. Errors only, scrubbed |
| Secrets | Azure Key Vault, read by the app's Managed Identity |
| CI/CD and IaC | GitHub Actions, Terraform |
| Tests | xUnit, NetArchTest, integration tests on real PostgreSQL (Testcontainers), Playwright |

## 1. Modules

One ASP.NET Core app on one Azure App Service. It serves both portals and the
API. Modules call each other in-process, only through `Contracts` projects.

| Module | Owns | Schema | Never holds |
|---|---|---|---|
| **Identity** | Validates the Entra token, roles, one-way keys, employee list and count (Microsoft Graph). **Stateless.** | none | Any stored data |
| **Surveys** | Surveys, versions, questions, options, rounds (schedule, state, eligible count) | `surveys` | Any employee ID, any answer |
| **Responses** | Participation, encrypted answers, shuffled answers, round results | `responses` | Any employee ID, any key or time on an answer |
| **Feedback** | Feedback items, one reply per item, HR inbox (pins, topics), owner index for My voice | `feedback` | An author |
| **Audit** | Append-only HR activity log, written through `IAuditLog` (BuildingBlocks) | `audit` | Any employee data |

Identity stops at the API: the database holds only one-way keys and encrypted
content. **No employee ID is stored anywhere.** The only IDs in the database
are HR staff IDs, in `audit.hr_action`.

### 1.1 Solution layout

```text
backend/
  src/
    Host/                    one app: endpoints, DI wiring, background jobs
    BuildingBlocks/          cross-cutting concerns (§1.3)
    Modules/
      Identity/              Contracts, Api, Application, Domain, Infrastructure
      Surveys/               (same five projects)
      Responses/             (same five projects)
      Feedback/              (same five projects)
  tests/                     UnitTests, ArchitectureTests, IntegrationTests
frontend/                    one React + TypeScript project, two portals
```

Identity has the five projects but no `DbContext` and no database package
(an architecture test enforces this).

Reference rules, checked by NetArchTest and by reading the `.csproj` files:

- `Contracts` and `Domain` reference nothing.
- `Application` references its own `Domain` and `Contracts`, and other
  modules' `Contracts` only.
- `Infrastructure` and `Api` reference their own `Application` (and `Domain`
  or `Contracts`), and `BuildingBlocks`.
- No module project references another module's `Api`, `Application`,
  `Domain` or `Infrastructure`.
- `BuildingBlocks` references no module.
- `Host` references each module's `Api` and `Infrastructure` for DI, nothing
  else from a module.
- No `DbContext` maps another module's schema. No cross-schema foreign keys.

### 1.2 Module communication

Plain C# interface calls inside one process. Each interface lives in the
callee's `Contracts` project, is implemented inside the callee and is
registered in DI.

```mermaid
flowchart LR
  RE[Responses] -- "1 GetOpenRoundAsync" --> SU[Surveys]
  RE -- "2 ForRound" --> ID[Identity]
  FE[Feedback] -- "3 Current" --> ID
  SU -- "4 CountAsync" --> ID
```

| # | Caller → callee | Contract method | When | Why |
|---|---|---|---|---|
| 1 | Responses → Surveys | `ISurveyCatalog.GetOpenRoundAsync(roundId)` | Employee submits answers | Is the round open? Load its questions |
| 2 | Responses → Identity | `IParticipationKeys.ForRound(roundId)` | Submit; "have I answered?" | One answer per person per round, without storing who |
| 3 | Feedback → Identity | `IOwnerKeys.Current()` | Send feedback; open My voice | Find your items, though items have no author |
| 4 | Surveys → Identity | `IEmployeeDirectory.CountAsync()` | A round opens | Save `eligible_n` for the response rate |
| 5 | Every module → Identity | `ICurrentUser.IsInRole()`, `ICurrentUser.HrActor` | Every request | Role checks; name the HR person for the log |
| 6 | Every module → BuildingBlocks | `IAuditLog.Record(action, target)` | Every HR action | HR actions traceable, HR identity only |
| 7 | Close job → Responses, Surveys | `CloseRoundAsync(roundId)`, `MarkClosedAsync(roundId)` | On the round's close date | Shuffle, delete participation, compute results |
| 8 | Reminder job → Identity, Responses | `ListAsync()`, `ForRound()`, `HasAnswered(part_key)` | Before close (**after the MVP**) | Find who to remind, in memory |

Method names are the ones in the diagrams. The code may add an `Async`
suffix to calls that read secrets or the database.

**Rule for every Contracts method: it never takes or returns both an
employee identity and content.** Checked by a NetArchTest reflection test and
on every PR that touches a `*.Contracts` project.

### 1.3 Cross-cutting building blocks

| Concern | What it provides |
|---|---|
| Auth | Entra token validation, app-role policies, the `ICurrentUser` implementation's helpers |
| Crypto | `EnvelopeCipher` (envelope encryption), HMAC helpers with one secret per purpose |
| Audit | `IAuditLog`: inserts the HR action record with plain SQL on the module's own connection and transaction (§3.5) |
| Validation and errors | Request validation, `ProblemDetails` responses that never echo request content |
| Logging | OpenTelemetry setup and the identifier-scrubbing processor |
| Background jobs | Hangfire setup and the base for the open-round and close-round jobs |
| Clock and IDs | Dates only for employee data, UUIDv4 identifiers |

## 2. Request flow

Every request carries an Entra token. There is **no anonymous endpoint
group**: the older design had one for anonymous threads, and the diagrams
dropped it. Roles come from Entra app roles, assigned by IT, not by the app.

| Group | Routes (working names) | Needs |
|---|---|---|
| Employee | `/api/me`, `/api/surveys/...`, `/api/feedback/...` | Employee (or HR) |
| HR | `/api/hr/*` | HR or HR Admin |
| HR Admin | `/api/admin/*` (audit log, read-only) | HR Admin |

Roles are checked on the server for every call, never only in a portal. The
role values are defined once, in BuildingBlocks (§6).

### 2.1 An employee answers a survey

1. The Employee portal sends the answers with the sign-in token.
2. **Identity** validates the token and makes `part_key` for this round
   (call 2). The employee's ID never leaves Identity.
3. **Surveys** confirms the round is open and loads the questions (call 1).
4. **Responses** saves, in **one transaction**, the participation row
   (`round_id`, `part_key`, unique per round) and the encrypted answers in
   `response_staging`. The answers carry no key and no timestamp. A second
   attempt hits the unique index and is refused.
5. **At the round's close date** the close job shuffles the answers from
   staging into `response`, deletes the participation rows, computes the
   results, and releases them only if **n ≥ 7**.

HR sees totals and shuffled written answers, only after close. HR never sees
who answered or who didn't.

### 2.2 An employee sends feedback and reads replies

- **Send:** the portal posts the item with the token. Identity makes
  `owner_key` (call 3). Feedback stores the encrypted item (no author column)
  and adds its ID to the caller's `owner_index` row (encrypted list of item
  IDs). Dates only (`sent_on`).
- **My voice:** `owner_key` → `owner_index` → decrypt the item IDs → load the
  items and replies. An item that is not in the caller's index returns 404,
  the same as one that doesn't exist.
- **HR:** the inbox shows items with pins and topics. The first HR open sets
  `hr_opened_on` ("Seen"). One reply per item; the first reply wins. Every HR
  action is written to the audit log (call 6).

### 2.3 Hosting settings

Bearer tokens only: the API sets no cookies. App Service ARR affinity is off
and App Service HTTP logs are off. *(Carried over from the earlier draft.)*

## 3. Data layer

One database (`crewvoice`), one schema per module plus `hangfire`. Each schema
has two logins: `<schema>_owner` (migrations only) and `<schema>_app` (the
running app, data access only), see §3.5. Each module's `DbContext` uses its
own `<module>_app` connection string. `crewvoice_admin` is for setup only and
never appears in an app connection string.

### 3.1 Schemas

```text
surveys                    responses                   feedback                 audit             hangfire
├─ survey                  ├─ participation (temp.)    ├─ item                  └─ hr_action      └─ Hangfire's own
├─ survey_version          ├─ response_staging         ├─ reply                                      tables (job state)
├─ question                ├─ response                 ├─ owner_index
├─ question_option         └─ round_result             └─ topic
└─ round
```

| Table | Columns that matter |
|---|---|
| `surveys.survey` | id, title, kind (one-time or recurring), scale, slug |
| `surveys.round` | survey, version, number, `opens_on`, `closes_on`, state (scheduled, open, closed), `eligible_n` |
| `responses.participation` | `round_id`, `part_key` (HMAC); unique per round; **deleted at close** |
| `responses.response_staging` | `round_id`, `payload_enc`; **no key, no time** |
| `responses.response` | `round_id`, `payload_enc`; shuffled at close; **no key, no time** |
| `responses.round_result` | `round_id`, n, totals; shown only if n ≥ 7 |
| `feedback.item` | type (question, idea, comment), `sent_on` (date), `body_enc`, `hr_opened_on`, `hr_unread`, `pinned`, `topic_id`. **No author column** |
| `feedback.reply` | `item_id` (unique), `body_enc`, `replied_on` (date), `owner_read` |
| `feedback.owner_index` | `owner_key` (HMAC), `item_ids_enc` |
| `audit.hr_action` | `hr_oid`, `hr_name`, action, target (for example "item 12"), `performed_at`. Append-only, HR staff only. No module `DbContext` maps it |
| `hangfire.*` | Hangfire's job tables. Arguments are IDs such as `roundId`, never identifiers or content |

Rules that apply to all tables:

- No employee ID in any table. HR staff IDs appear only in `audit.hr_action`.
- Dates only for employee data (no timestamps). Anonymous rows use random
  UUIDv4 IDs.
- No cross-schema foreign keys. An ID that points into another schema is a
  plain `uuid` column checked in application code.
- No `EnableSensitiveDataLogging` anywhere (CI greps for it).
- Each `DbContext` keeps its `__EFMigrationsHistory` table in its own schema.

### 3.2 One-way keys

```text
key = HMAC(K_purpose, purpose ‖ subject ‖ scope)
```

A different secret per purpose, kept in Key Vault, so no two keys can be
compared.

| Key | Formula | Used for |
|---|---|---|
| `part_key` | `HMAC(K_part, round_id ‖ oid)` | One answer per person per round. Per round, so the same person has an unlinkable key in each round |
| `owner_key` | `HMAC(K_owner, oid)` | Finding your own items in My voice |

Only Identity ever holds the `oid`, in memory, for the current request. A
database administrator without the HMAC secrets cannot turn a key back into a
person.

### 3.3 Encryption

Envelope encryption for answers, feedback items and replies. *(Carried over
from the earlier draft; the diagrams only say "encrypted".)*

- **DEK**: random AES-256 key, data encrypted with AES-256-GCM.
- **KEK**: RSA-3072 in Key Vault, one per encrypting module (Responses,
  Feedback). The public key wraps the DEK locally. Only Key Vault can unwrap.
- The wrapped DEK is stored inside the same blob as the ciphertext, so each
  row is self-describing.
- A separate app-held HMAC key signs the whole blob.
- Payloads are length-padded before encryption.
- Use `EnvelopeCipher` from BuildingBlocks. Never write your own crypto.

How many DEKs, and for what (one per round, per item, per row) is an open
point in §11.3.

### 3.4 URLs

No personal IDs and no encoded IDs in URLs. Resource IDs are random UUIDs.

### 3.5 Database logins, migrations and the audit write

Decided in PR #12.

| Login | Used by | Rights |
|---|---|---|
| `<schema>_owner` | The EF migration bundle, in the deploy pipeline only | Owns its schema (create, alter, drop). Nothing in any other schema |
| `<schema>_app` | The running app | `SELECT`, `INSERT`, `UPDATE`, `DELETE` on its own tables and sequences. No DDL |
| `audit_app` | HR Admin's audit read | `SELECT` only on `audit.hr_action` |
| `hangfire_owner`, `hangfire_app` | Hangfire storage | Same split, on the `hangfire` schema only |

- **Migrations never run at app startup.** Each module's migrations are built
  as an EF migration bundle and run in the deploy pipeline as `<module>_owner`.
  A bug or an injection in the app cannot alter or drop tables, and no
  schema-changing secret is in the app's configuration. Local development runs
  the same bundle.
- **Default privileges.** The local init script sets default privileges for each
  `_owner`, so every table a migration creates is already usable by the
  matching `_app` login.
- **Audit write.** `IAuditLog.Record` inserts into `audit.hr_action` with plain
  SQL, on the module's own connection and transaction, so the row commits or
  rolls back with the HR action. Every module's `_app` login has `INSERT` only
  on that table (no `SELECT`, `UPDATE` or `DELETE`), and a trigger rejects
  `UPDATE` and `DELETE`. The app generates the row ID, so the insert has no
  `RETURNING` (that would need `SELECT`). The `audit` schema belongs to
  `audit_owner`. Who creates the table is OD-5 (§11.2).

## 4. Background work

| Job | Schedule | Does |
|---|---|---|
| Open rounds | daily | Open rounds whose `opens_on` has arrived; save `eligible_n` (call 4) |
| Close rounds | daily or hourly | For rounds past `closes_on`: shuffle staged answers into `response`; delete participation; compute results; release if n ≥ 7; mark the round Closed (call 7) |
| Reminders | after the MVP | Check who hasn't answered **in memory**; the Teams bot sends the same message to everyone. Nothing stored or logged |

Close must be safe to run twice and safe if it stops half-way. A submit that
arrives while a round closes is refused. Job arguments carry IDs only, never
content. One instance for the MVP. Jobs run on Hangfire (Hangfire.PostgreSql),
whose tables live in the `hangfire` schema with their own logins, so job data
never sits in a module schema. Keep a short retention for job history.

## 5. Scope of the MVP

In: employee and HR portals, surveys with rounds, feedback with one reply,
My voice, HR inbox, HR activity log, results at n ≥ 7.

Not in the MVP: email, the Teams bot and reminders, Report a concern
(confidential reporting). Diagram A shows the Teams bot in the MVP; diagram B
and the rules say after the MVP. This document follows the rules; confirm
with the product owner.

## 6. AuthN and roles

| Role (value in the token) | Can |
|---|---|
| Employee (`Employee`) | Answer surveys, send feedback, My voice |
| HR (`CrewVoice.HR`) | Create and manage surveys, view results, handle the feedback inbox |
| HR Admin (`CrewVoice.HRAdmin`) | Everything HR can do, plus read the audit log (read-only) |

IT assigns roles in Entra. The app never assigns roles. The role values are
defined once, in BuildingBlocks, and referenced from there. Resource checks
live in handlers: an employee reaches only items in their own owner index, and
the results endpoint refuses any round below the group-size threshold. Diagram
A has no HR Admin; this document follows diagram B and the rules.

Eligibility (who counts as an employee, for `eligible_n` and reminders) comes
from the Graph employee list.

## 7. Observability

One Application Insights resource, errors only, scrubbed:

- Log level `Warning` and above in production.
- No request or response bodies, no headers, no SQL text on dependency
  telemetry.
- Application Insights IP masking stays on.
- One OpenTelemetry processor strips IPs, user IDs, `oid` and any field
  matching `%oid%`, `%email%` or `%code%` before export.
- Do not log exception messages that may carry content.
- CI runs an end-to-end test that submits a survey and sends feedback, then
  checks telemetry and the database for leaked identifiers.

## 8. Secrets

- One Key Vault. The app's Managed Identity reads it. No secrets in code,
  config or logs.
- Separate secrets per purpose: one KEK per encrypting module, one HMAC secret
  each for `part_key` and `owner_key`, one for sealing blobs.
- Separate Postgres credentials per login (`<schema>_owner` and
  `<schema>_app`). The owner credentials belong to the deploy pipeline only,
  never to the app's configuration.
- One app means one process, so these are guards against mistakes, not a wall
  between modules. The module reference rules (§1.1) do the rest.
- No humans have `unwrapKey` or `get` in production.

## 9. IaC and CI/CD

- Terraform for Azure resources and the Entra objects (provider `azuread`).
  Environments live under `infrastructure/environments/`.
- GitHub Actions: build, test, NetArchTest module rules, PR title and
  description checks, a required privacy test suite, plan and apply with
  approval gates, one EF migration bundle per module run as that module's
  `_owner` login.
- GitHub Projects tracks the work. Local development uses
  `docker compose up -d`; the init script creates the `surveys`, `responses`,
  `feedback`, `audit` and `hangfire` schemas, each with an `_owner` and an
  `_app` login.

## 10. Known residual risks

- Network or VPN logs correlating access times.
- Someone with live key access.
- While a round is open, `participation` and `response_staging` rows written
  in one transaction share a transaction ID. A database administrator watching
  live data could pair them until the round closes. Deleted participation rows
  also survive in backups for the backup window.
- During the submit request the process holds both the caller's identity and
  the answers in memory, in separate objects. Nothing links them once stored.
- Self-identifying free text (PR-06) is only a UI warning, not solved in code.

## 11. Decisions and open points

### 11.1 The four decisions, now answered

All four were open in the first version of this draft. The team answered them
in PR #12 (recorded in `CLAUDE.md` "Decisions"). Tech lead sign-off is still
part of approving the TDD.

**OD-1 — .NET version.** *Decided: .NET 11.* Every `.csproj` targets
`net11.0`. Do not downgrade. (The review preferred .NET 10 LTS, supported until
November 2028; the team chose .NET 11.)

**OD-2 — Background jobs.** *Decided: Hangfire* with Hangfire.PostgreSql.
Hangfire stores job arguments in its own tables, so arguments carry only an ID
such as `roundId`. The tables live in a `hangfire` schema with their own
`hangfire_owner` and `hangfire_app` logins. Jobs stay plain classes with
idempotent steps. Plain hosted services with an advisory lock were the
alternative.

**OD-3 — How the audit row is written.** *Decided: plain SQL on the module's
own connection and transaction* (the earlier "option A"). `IAuditLog.Record`
(BuildingBlocks) inserts into `audit.hr_action`. Every module login has
INSERT-only on it, a trigger rejects UPDATE and DELETE, the app generates the
row ID (no `RETURNING`), and no module `DbContext` maps the table. HR Admin
reads the log through a separate SELECT-only `audit_app` login. Why: one
database transaction is the only way to guarantee an action never succeeds
without its log row. A separate connection, an outbox or an async write could
lose it. See §3.5.

**OD-4 — Entra app role values.** *Decided:* `Employee`, `CrewVoice.HR` and
`CrewVoice.HRAdmin`. HR Admin has everything HR has, plus read-only access to
the audit log. The values are defined once, in BuildingBlocks.

**Also decided in PR #12: migrations.** They run in the deploy pipeline as an
EF migration bundle under `<schema>_owner`, never at app startup. The app
runs as `<schema>_app`. Integration tests use Testcontainers.

### 11.2 Open points

**OD-5 — Who creates `audit.hr_action`, its trigger and the grants.**
*Status: open. Proposal, needs tech lead approval.* There is no Audit module
project and no `DbContext` may map the table, so no EF migration set owns it.
Proposal: a plain SQL migration, run by the deploy pipeline as `audit_owner`,
in the same stage as the EF bundles and before them (locally, a one-shot step
in `docker compose` after the database is healthy). It creates the table, a
trigger that rejects UPDATE, DELETE and TRUNCATE, and the grants, and it is
idempotent. Alternatives: a small `Audit.Migrations` project with its own EF
bundle (adds a project and a `DbContext`), or the local init script (runs only
when a volume is first created, never in Azure). Until decided, the init
script sets default privileges for `audit_owner`, so the INSERT-only and
SELECT-only grants apply to whichever table it creates.

### 11.3 Other points to confirm

Not settled either.

| Topic | Note |
|---|---|
| Teams bot timing | Diagram A: MVP. Diagram B and the rules: after the MVP. This document: after the MVP (§5) |
| Anonymous endpoint group | Dropped. Every call carries a token. Confirm no anonymous entry point is wanted |
| Database authentication in Azure | One Managed Identity cannot be several PostgreSQL logins. Connection strings per module login in Key Vault, or one managed identity per module |
| Retention | Participation and staging are deleted at close. How long `response`, `round_result`, feedback, backups and telemetry are kept is not set |
| Rounds that close below 7 | Results are withheld. What happens to the encrypted answers is not set (default: keep, never show) |
| DEK granularity | Earlier draft: per batch or thread. Proposed now: one per round for answers, one per item for feedback |
| Group-size threshold | 7 in both diagrams. Keep it in one named constant or one configuration value |
| HR and the Employee role | Whether HR must also hold Employee to answer surveys. Not decided; endpoints currently accept Employee or HR |

## Appendix A — how participation and answers stay apart

Two tables in one schema, written together, then separated:

| | `responses.participation` | `responses.response_staging` → `response` |
|---|---|---|
| Says | "this key answered this round" | "someone answered this" |
| Holds | `round_id`, `part_key` | `round_id`, encrypted payload |
| Has an employee ID? | No: a one-way key | No |
| Has a time or a key? | No time | No key, no time |
| Written | On submit, in the same transaction as the staging row | On submit (staging); shuffled into `response` at close |
| Deleted | **At close** | Staging is emptied at close |

A three-person example. Before close:

```text
participation          response_staging
round R1, key k1       round R1, payload <enc>
round R1, key k2       round R1, payload <enc>
round R1, key k3       round R1, payload <enc>
```

There is no column, key or time that says which payload belongs to `k2`. At
close the payloads are shuffled into `response`, and the three participation
rows are deleted:

```text
participation          response
(empty for R1)         round R1, payload <enc>   (random order)
                       round R1, payload <enc>
                       round R1, payload <enc>
```

Why this holds up:

- **No employee ID is stored**, so there is nothing to look up. `part_key` is
  made by Identity from `HMAC(K_part, round_id ‖ oid)` and cannot be reversed.
- **The key is per round**, so the same person's keys in two rounds cannot be
  matched.
- **Answers carry no key and no time**, and they are shuffled at close, so
  insertion order cannot rebuild the link.
- **Participation is deleted at close**, which removes the last link between a
  person and their answers.
- **One transaction** for participation and staging means a crash can't leave
  "answered" without the answer, or an answer without a record.

Feedback works the same way with a different shape: items have no author,
and the only link from a person to their items is `owner_index`, an encrypted
list reachable only with the person's `owner_key`.

## Appendix B — what changed from the earlier draft

| Earlier draft | Now |
|---|---|
| Module **Users** holding an employee directory, HR directory and `survey_respondents` | Module **Identity**: stateless, no tables. Employee list and count come from Graph |
| Employee `oid` lived in the `users` schema | No employee ID stored anywhere |
| `survey_respondents`: names who responded | `responses.participation`: a one-way key, deleted at close |
| Module **Conversations**: anonymous 1:1 threads, access codes, `case_ref` | Module **Feedback**: signed-in items, one reply per item, owner index |
| Two endpoint groups, one anonymous | One group, a token on every call |
| In-memory response buffer, flushed every 30–60 minutes | Answers written at once to `response_staging`; shuffled at round close |
| `cohort_insight` and `non_response_rate` | `round_result`, released only after close and only at n ≥ 7 |
| Non-respondent report for HR | None. HR never sees who didn't answer |
| `hr_audit_log` inside `conversations` | Separate `audit` schema, written on the module's own transaction (OD-3) |
| Roles: Employee, HR, HR Admin as `CrewVoice.*` | Same values (`Employee`, `CrewVoice.HR`, `CrewVoice.HRAdmin`), now confirmed (OD-4). HR Admin includes HR |
| Bicep | Terraform |
| Migrations at startup, one login per module | Migration bundle in the deploy pipeline as `<schema>_owner`; the app runs as `<schema>_app` |

## Sources

- Diagram A: "Crew Voice – Final Architecture (MVP)".
- Diagram B: "Crew Voice · MVP architecture".
- The architecture review meeting summary.
- `CLAUDE.md`, `.claude/rules/` and `backend/CLAUDE.md` (updated in PR #6 and PR #12).

The diagrams and the review are kept outside the repository. This file is the
only architecture description in version control until the TDD is approved.
