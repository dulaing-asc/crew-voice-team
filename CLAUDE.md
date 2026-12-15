# Crew Voice

Ascentic's internal feedback and survey platform. Employees answer surveys
and send feedback (questions, ideas, suggestions, comments) and see replies.
HR runs surveys, reads the shared inbox and tracks results. **Protecting
employee identity is the central design constraint.** MVP due 31 Dec 2026.

Read first: `README.md`, `CONTRIBUTING.md` and `docs/architecture.md`
(interim draft, until the Technical Design Document is approved). Four
decisions in it are still open: see "Open decisions".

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

## Open decisions (resolve before building)

Not decided. Ask, or keep the choice behind one switch. Details and options:
`docs/architecture.md` §11.

- **OD-1 .NET version**: diagram A says .NET 11, diagram B and the review say
  .NET 10 LTS. Every `.csproj` targets `net11.0`. Do not change it.
- **OD-2 Background jobs**: Hangfire (diagram A) or hosted services (diagram B,
  the review). Write jobs as plain classes; add no job library.
- **OD-3 Audit write**: how a module writes `audit.hr_action` in the same
  transaction as the HR action across schemas and logins. Call
  `IAuditLog.Record` only; create no audit table yet.
- **OD-4 Entra role values**: roles are Employee, HR, HR Admin; the values in
  the token and HR Admin's reach are not set. Keep them in one place.

There is no anonymous endpoint group: every call carries a token.

## Commands

```bash
cp .env.example .env && docker compose up -d   # PostgreSQL 17 on 127.0.0.1:5432
dotnet build backend/CrewVoice.slnx
dotnet test backend/CrewVoice.slnx
docker compose down -v                         # wipe local data
```

Frontend commands: see `frontend/` once it is scaffolded.

## Database

One database (`crewvoice`), one schema and one login role per module, each
limited to its own schema. `crewvoice_admin` is for setup only and must never
appear in an app connection string. Never read or edit `.env`.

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
