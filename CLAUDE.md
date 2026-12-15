# Crew Voice

Ascentic's internal feedback and survey platform. Employees answer surveys
and send feedback (questions, ideas, suggestions, comments) and see replies.
HR runs surveys, reads the shared inbox and tracks results. **Protecting
employee identity is the central design constraint.** MVP due 31 Dec 2026.

Read first: `README.md`, `CONTRIBUTING.md` and `docs/architecture.md`
(interim draft, until the Technical Design Document is approved). Its
section 11 records the four decisions below as answered. One point is still
open there: who creates `audit.hr_action` (OD-5, a proposal).

## Architecture in one paragraph

Modular monolith: one ASP.NET Core app on one Azure App Service serving two
React portals (Employee, HR) from one React project. One PostgreSQL database
with **one schema and one login per module**. Four modules: **Identity**
(stateless, stores nothing), **Surveys**, **Responses**, **Feedback**. Modules
call each other in-process, only through `Contracts` projects. Identity stops
at the API: the database holds only one-way keys and encrypted content.

## Modules and data

| Module | Owns | Schema |
| --- | --- | --- |
| Identity | Validates the Entra token, roles, one-way keys, employee list and count (Graph). Stores nothing. | none |
| Surveys | Surveys, versions, questions, options, rounds (schedule, state, `eligible_n`) | `surveys` |
| Responses | Participation, encrypted answers, round results | `responses` |
| Feedback | Items, one reply per item, HR inbox (pins, topics), `owner_index` for My voice | `feedback` |
| Audit | Append-only HR activity log (`audit.hr_action`), written through `IAuditLog` in BuildingBlocks | `audit` |

Contracts calls (all in-process, through each module's `Contracts` project):

1. Responses → Surveys: `ISurveyCatalog.GetOpenRoundAsync(roundId)`
2. Responses → Identity: `IParticipationKeys.ForRound(roundId)`
3. Feedback → Identity: `IOwnerKeys.Current()`
4. Surveys → Identity: `IEmployeeDirectory.CountAsync()`
5. Every module → Identity: `ICurrentUser.IsInRole()`, `ICurrentUser.HrActor`
6. Every module → BuildingBlocks: `IAuditLog.Record(action, target)`
7. Close job → Responses, Surveys: `CloseRoundAsync`, `MarkClosedAsync`
8. Reminder job → Identity, Responses (after MVP): `ListAsync`, `ForRound`,
   `HasAnswered(part_key)`

## Layout

```text
backend/        .NET solution (CrewVoice.slnx): src/Host, src/BuildingBlocks,
                src/Modules/<Module>/<Module>.<Layer>, tests/
frontend/       one React + TypeScript project, two portals (employee, hr)
infrastructure/ Docker init scripts, IaC per environment
docs/specs/     one numbered spec per feature (source of truth for features)
docs/adr/       architecture decision records
docs/architecture.md   interim architecture draft (until the TDD is approved)
```

Data modules have five projects: `Contracts`, `Api`, `Application`, `Domain`,
`Infrastructure` (Clean Architecture). Identity has no database, so no
`DbContext`.

## Non-negotiable rules (anonymity)

1. **No employee ID is stored anywhere.** Only HR staff IDs, in
   `audit.hr_action`. Employees are recognised through one-way keys
   (HMAC, a different Key Vault secret per purpose): `part_key` per round,
   `owner_key` for My voice.
2. No Contracts method takes or returns both an employee identity and
   content.
3. Answers carry no key and no timestamp. Participation (`part_key`, unique
   per round) is deleted when the round closes. Answers are staged, then
   shuffled at close.
4. Results are released only after close, and only if n ≥ 7.
5. Feedback has no author column. Dates only for employee data, no
   timestamps. Feedback, replies and answers are encrypted.
6. One schema and one `DbContext` per module. No keys across schemas, no
   cross-schema mapping. A module references another module's `Contracts`
   only.
7. Every request carries an Entra token. Roles: Employee, HR (`/api/hr/*`),
   HR Admin (`/api/admin/*`, audit log read-only). Roles are assigned by IT in
   Entra, not by the app.
8. HR actions are logged append-only, in the same transaction as the action,
   with HR identity only, never employee data.
9. Never log, trace or store identifiers, answers or message text. Telemetry
   is errors only and scrubbed (no IPs, IDs or content). Reminder checks run
   in memory; nothing is stored or logged.
10. Never put real employee data in code, tests, fixtures, issues or commits.
    Test data is synthetic.

Not in MVP: email, the Teams bot and reminders, Report a concern.

Details: `.claude/rules/anonymity.md`, `backend-modules.md` and `testing.md`.

## Survey submission flow

Portal sends answers with the token → Identity validates the token and makes
`part_key` (call 2) → Surveys confirms the round is open and loads questions
(call 1) → Responses saves participation and encrypted answers in one
transaction → at the round's close date a job shuffles answers, deletes
participation and releases results if n ≥ 7.

## Decisions

- **.NET 11.** Every `.csproj` targets `net11.0`. Do not downgrade.
- **Background jobs use Hangfire** (Hangfire.PostgreSql). Hangfire stores job
  arguments in its own tables, so arguments carry only an ID such as
  `roundId`, never identifiers or content. Its tables live in their own
  `hangfire` schema with their own logins (see Database), so job data never
  sits in a module schema.
- **The modules are Identity and Feedback**, not Users and Conversations.
  Schemas: `surveys`, `responses`, `feedback`, `audit`.
- **All endpoints are authenticated** (a token on every call). There is no
  anonymous endpoint group. Treat it that way until told otherwise.
- **Entra roles** are `Employee`, `CrewVoice.HR` and `CrewVoice.HRAdmin`
  (the values from the earlier architecture doc). HR Admin has everything HR
  has, plus read-only access to the audit log. Define the role values once, in
  BuildingBlocks, and reference them from there.
- **Audit rows are written on the module's own connection and transaction.**
  `IAuditLog.Record` (BuildingBlocks) inserts into `audit.hr_action` with
  plain SQL, so the row commits or rolls back with the HR action. Every
  module's runtime login has INSERT-only on `audit.hr_action` (no SELECT,
  UPDATE or DELETE, and a trigger rejects UPDATE and DELETE). The app
  generates the row ID, so no `RETURNING`. No module `DbContext` maps the
  audit table. HR Admin reads the log through a separate SELECT-only
  `audit_app` login. *Why:* a single database transaction is the only way to
  guarantee an action never succeeds without its log row. An outbox or async
  write could lose it.
- **Migrations run in the deploy pipeline, never at app startup.** Each
  schema has an `<module>_owner` login that owns it and is used only by the
  EF migration bundle. The running app uses `<module>_app`, which has data
  access only. *Why:* least privilege. A bug or injection in the app cannot
  alter or drop tables, and no schema-changing secret sits in app config.
  Local dev runs the same bundle.

## Commands

```bash
cp .env.example .env && docker compose up -d   # PostgreSQL 17 on 127.0.0.1:5432
dotnet build backend/CrewVoice.slnx
dotnet test backend/CrewVoice.slnx
docker compose down -v                         # wipe local data
```

Frontend commands: see `frontend/` once it is scaffolded.

## Database

One database (`crewvoice`). One schema per module (`surveys`, `responses`,
`feedback`, `audit`) plus `hangfire`. Each schema has two logins:
`<module>_owner` (migrations only, deploy step) and `<module>_app` (runtime,
data access only), each limited to its own schema. The local script
(`infrastructure/docker/postgres/init/01-modules.sh`) creates all of them, with
default privileges so every table the owner creates is usable by its `_app`
login. On `audit`, the module `_app` logins get INSERT only and `audit_app`
gets SELECT only. `crewvoice_admin` is for setup only and must never appear in
an app connection string. Never read or edit `.env`.

## Git workflow

- Branch: `<type>/<issue-number>-<short-slug>`, lowercase, max 50 chars.
- Commits: `<type>(<scope>): <subject>`, imperative, lowercase, max 72 chars.
  Scopes: identity, surveys, responses, feedback, audit, blocks, web-employee,
  web-admin, web, db, infra, ci.
- PR title is a Conventional Commit; description has `Closes #<n>` on its
  own line. Squash merge only. Add `privacy-review` for anonymity-sensitive
  changes.
- Do not commit, push or open a PR unless asked. Full rules:
  `docs/commit-and-branch-guidelines.md`.

## How we build a feature

spec (approved) → plan → scaffold → tests first → implement → verify.

- Specs live in `docs/specs/NNN-slug.md`. Do not build from a spec whose
  status is not `Approved`. See @docs/specs/README.md.
- Every acceptance criterion maps to a test.
- Every spec and PR must answer: what is the anonymity impact?

## Working style

- Prefer the smallest change that meets the spec. No speculative abstractions.
- Follow existing conventions in the module you touch.
- When unsure about a privacy question, stop and ask. Do not guess.
- Run build and tests before saying work is done.

## Where things are configured

- `.claude/rules/`: path-scoped rules, loaded when matching files are touched
- `.claude/commands/`: `/plan`, `/fix-issue`
- `.claude/skills/spec/`: interviews you and writes a spec
- `.claude/agents/`: `code-reviewer`, `test-writer`
- `.claude/hooks/`: blocks access to `.env` and other secrets
- `.claude/skills/crewvoice-dotnet-*`: backend how-to skills (modules, CQRS,
  anonymity, crypto, auth, jobs, audit, testing); see `.claude/skills/README.md`
- `backend/CLAUDE.md`: backend-specific conventions
