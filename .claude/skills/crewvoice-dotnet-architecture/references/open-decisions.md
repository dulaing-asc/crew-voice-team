# Open and Resolved Architecture Decisions

The two architecture diagrams disagree with each other in places. Both also disagree with the merged team rules (`CLAUDE.md`, `backend/CLAUDE.md`, `.claude/rules/*.md`), which were written from the older `docs/local/ARCHITECTURE.md` draft. **Do not silently resolve any OPEN item or conflict.** When a task depends on one, say so and ask, or isolate the choice behind one constant/option and say so.

Sources:
- **A**: "Crew Voice – Final Architecture (MVP)" (`docs/local/Architecture-updated.png`)
- **B**: "Crew Voice · MVP architecture" (`docs/local/Architecture-updated-claude.png`)
- **Brief**: the team brief these skills were built from (stateless Identity, Hangfire, atomic participation + staging, separate HMAC secrets, NetArchTest privacy tests)
- **Rules**: `CLAUDE.md`, `backend/CLAUDE.md`, `.claude/rules/anonymity.md`, `backend-modules.md`, `testing.md` (merged in PR #3, commit `0b6996a`)
- **Repo**: `.csproj` files, `infrastructure/docker/postgres/init/01-modules.sh`, `infrastructure/environments/dev`, `.github/workflows/`

**Decision taken for these skills (2026-12-15):** where Brief + diagrams and Rules conflict, the skills follow **Brief + diagrams** (they match the newer architecture review) and list the conflict below. Naming that the brief leaves open is taken from the repo. The rules are not edited by the skills. The team should update them or overrule the skills.

When something is decided, move it to **Resolved**, record who decided and when, and update every skill that mentions its ID (`grep -rn "D-<n>\|C-<n>" .claude/skills`).

---

## Resolved

| ID | Topic | Resolution | Evidence |
|---|---|---|---|
| D-1 | .NET version | **.NET 11** (`net11.0`) | A: .NET 11. B: .NET 10 (LTS). Every `.csproj` targets `net11.0`; `Host.csproj` uses `Microsoft.AspNetCore.OpenApi 11.0.1`; the team stated .NET 11. `backend/CLAUDE.md` notes the review recommended .NET 10 and asks to check before changing. |
| D-5 | Schema and role names | `surveys`, `responses`, `conversations` (+ `users`); roles `<module>_app`; `crewvoice_admin` for setup only | `01-modules.sh` and `CLAUDE.md`. A's `svc_*` and B's `feedback`/`audit` names are superseded. |
| D-7 | Feedback module name | Module **Conversations** (described as feedback); route `/api/conversations`; commit scope `conversations` | Brief: "Feedback (Conversations)"; A, Rules, init script and PR scopes use conversations. |
| D-12 | BuildingBlocks and Domain | Domain references nothing, or a tiny primitives project, never all of BuildingBlocks. Skills call it `BuildingBlocks.Primitives` (not created yet, name is a proposal). | `backend-modules.md` |
| D-15 | Workflows folder | `.github/workflows/` (exists, `pr-checks.yml`). The empty `.github/workflow/` can be deleted. | Repo |
| D-17 | Package versions | Per-`.csproj` until `Directory.Packages.props` is added | `backend/CLAUDE.md` |
| R-2 | IaC | Terraform + GitHub Actions | A; `infrastructure/environments/dev`. Bicep mentions in the draft doc are stale. |
| R-3 | Messaging | None: direct in-process calls through Contracts | A, B, Rules |
| R-4 | Minimum group size | From configuration (`Anonymity:MinimumGroupSize`), default **7**, never hard-coded | A and B use 7; `anonymity.md` requires a configured value |

---

## Conflicts: Brief + diagrams vs merged Rules

The skills follow the left column. Each needs a team decision and then an update to the rules **or** the skills.

| ID | Topic | Brief + diagrams (skills follow) | Rules (`CLAUDE.md`, `.claude/rules`) |
|---|---|---|---|
| **C-1** | Participation / duplicate prevention | Identity computes `part_key = HMAC(K_part, round_id ‖ oid)`. Responses stores `participation(round_id, part_key)` with `UNIQUE`, in the **same transaction** as the encrypted staging row. Deleted at round close. | Users module records who responded in `users.survey_respondents` via `IParticipation.TryRecordAsync(surveyId)`. "Do not write participation and the response in the same request or transaction." |
| **C-2** | Background jobs | **Hangfire** (Hangfire.PostgreSql), IDs-only job arguments | "Background jobs are hosted services that take a Postgres advisory lock" |
| **C-3** | Feedback access | Employee **signs in**; items carry no author; `owner_index(owner_key = HMAC(K_owner, oid))` powers My voice; access check = item id in caller's index | Anonymous `/api/conversations/*` group behind an anonymity guard that **rejects any `Authorization` header**, random access codes, `case_ref`, `thread_*` tables, HR `assigned_hr_oid` |
| **C-4** | Identity vs Users | Stateless **Identity** module, no tables. Employee `oid` is stored **nowhere**. | `oid` lives only in the `users` schema / `Users.*` projects; `users_app` role; scaffold has `Users` (also D-6) |
| **C-5** | Contracts names | `ISurveyCatalog.GetOpenRoundAsync`, `IParticipationKeyProvider`, `IOwnerKeyProvider`, `IEmployeeDirectory`, `ICurrentUser`, `IRoundLifecycle`, `IRoundCloser`, `IParticipationLookup` (D-9) | `IParticipation`, `ISurveyCatalog.GetOpenSurveyAsync(surveyId)`, `ISurveyCatalog.GetLastClosedAsync(n)`, `IHrDirectory` |
| **C-6** | Unlinkable writes | Encrypted answer written **immediately** to `response_staging` (no key, no time); shuffled into `response` at round close | Responses buffered **in memory**, flushed by a batch job every 30–60 min (the review flagged buffer loss on restart) |
| **C-7** | Results and reporting tables | `round_result` per round; no named non-respondent report (review blocker 1) | Exports read only `cohort_insight` and `non_response_rate`; `/api/users/non-respondents` exists in the draft |
| **C-8** | Recurring rounds | Keys and uniqueness are **per round** | Per survey (`IParticipation.TryRecordAsync(surveyId)`); the review's blocker 4 |
| **C-9** | Encryption granularity | DEK per staging row, re-encrypted under one DEK per round at close; DEK per feedback item | "A random DEK per batch or thread" (compatible in spirit; per-round = batch, per-item = thread) |

---

## Open: conflicts between the diagrams

| ID | Topic | Diagram A | Diagram B | Repo / Rules | Impact on code |
|---|---|---|---|---|---|
| **D-2** | **HR roles** | Two app roles: `Employee`, `HR User`. No HR Admin; IT assigns HR in Entra. | `Employee`, `HR`, `HR Admin`; `/api/hr/*` needs HR, `/api/admin/*` needs HR Admin | Draft doc: `CrewVoice.HR`, `CrewVoice.HRAdmin`; review: "start with one HR role". No `AzureAd` config or Terraform `azuread` yet. | Role **values** and whether an Admin policy exists. Skills use `Roles.Employee` / `Roles.Hr` constants with placeholder values. No HR Admin policy until decided. |
| **D-3** | **HR audit log / audit schema** | No audit log, no audit schema | `audit.hr_action` (hr_oid, hr_name, action, target, performed_at), append-only, same transaction as the action, 4th schema | Rules: HR `oid`s allowed in `conversations.*` (`hr_audit_log`); init script creates no `audit` schema or role | Where `hr_action` lives (an `audit` schema with INSERT-only grants for every module role, one table per module schema, or `conversations` only) and whether it ships in the MVP. `IAuditLog` makes this a configuration change. |
| **D-4** | **Teams integration** | Teams bot in the MVP: reminders to people who haven't answered; Reminder Job in the job list | Teams bot "after MVP"; "Not in MVP: email, Teams bot, Report a concern" | Rules: notifications audience-wide, never content | Whether the Reminder job, `IRoundReminderService` and a Teams sender are built now. Skills document the design, marked pending D-4. |
| D-6 | Users scaffold vs Identity | Identity (stateless) | Identity, "stores nothing" | `Users.*` projects exist; Rules say Users (C-4) | Rename `Users` → `Identity`, or keep the name `Users` for a stateless module. Skills use **Identity**. |
| D-8 | HR route layout | `/api/me`, `/api/surveys`, `/api/surveys/{id}/results`, `/api/conversations` | `/api/hr/*`, `/api/admin/*` | Draft doc: `/api/cases`, `/api/users/non-respondents` | Only the group prefix changes. Skills show A's routes with the HR policy on the group. |
| D-9 | Contract method names | `GetRoundAsync`, `GetPartKeyAsync`, `GetOwnerKeyAsync`, `IsInRoleAsync` | `GetOpenRoundAsync`, `ForRound`, `Current`, `CountAsync`, `IsInRole`/`HrActor`, `IAuditLog.Record` | See C-5 | Working names: `GetOpenRoundAsync`, `GetPartKeyAsync`, `GetOwnerKeyAsync`, `IEmployeeDirectory.CountAsync`, `ICurrentUser.IsInRole` (sync claim check), `GetHrActor()`, `IAuditLog.Record`. |
| D-14 | Feedback item date | `Item` has no sent date | `item.sent_on (date)` | – | Inbox "filter by month" needs it. Skills include `SentOn` (`DateOnly`), marked D-14. |

## Open: gaps nobody has settled

| ID | Topic | Why it matters | Skill default until decided |
|---|---|---|---|
| D-10 | Hangfire storage schema and DB role | Hangfire.PostgreSql creates its own tables (default schema `hangfire`). Not in the diagrams or the init script. Job state stores exception text. | Dedicated `hangfire` schema + its own role; IDs-only arguments; short expiry. |
| D-11 | DB authentication in Azure | One Managed Identity cannot be four distinct PostgreSQL logins. | Connection string per module role from Key Vault; alternative: one user-assigned MI per module. |
| D-13 | Which login runs migrations | Module roles own their schemas, so they could. `backend/CLAUDE.md`: "not decided, ask before wiring it". | Development: `MigrateAsync` at startup. Anything else: ask. |
| D-16 | MediatR version/licence | MediatR 13+ is commercially licensed; 12.x is Apache-2.0. | Keep the MediatR pattern; pick 12.x, buy a licence, or write a small in-house dispatcher with the same interfaces. |
| D-18 | Who counts as an employee | Eligible count and reminder audience come from Graph. | Users assigned the `Employee` app role on the API's enterprise app. |
| D-19 | Retention periods | Participation and staging are deleted at close. Retention of `response`, `round_result`, feedback, Hangfire history, App Insights and backups is not specified. | No automatic purge beyond the decided deletions; flag in reviews. |
| D-20 | Rounds closing below the threshold | Results are withheld, but what happens to the encrypted answers? | Keep encrypted, never shown, no partial totals. |
| D-21 | Residual timing risk within one transaction | Rows written in one PostgreSQL transaction share `xmin`. A DBA watching live data can pair `participation`↔`response_staging` (until close) and `owner_index`↔latest `item`. Backups/WAL keep deleted participation for the backup window. | Document as residual risk for the anonymity sign-off; never claim otherwise. |
| D-22 | Integration-test database runner | Testcontainers vs the compose database (`testing.md`: not decided, Testcontainers recommended). | Testcontainers, built from `01-modules.sh`. |
