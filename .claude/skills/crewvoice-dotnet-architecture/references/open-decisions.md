# Open and Resolved Architecture Decisions

The two MVP architecture diagrams disagreed with each other and with the first version of the team rules. PR #6 (`docs/5-claude-config-mvp-diagrams`, issue #5) brings `CLAUDE.md` and `.claude/rules/*.md` in line with the diagrams. These skills follow the diagrams and the rules from that PR. **Do not silently resolve any OPEN item.** When a task depends on one, say so and ask, or isolate the choice behind one constant/option and say so.

Sources:
- **A**: "Crew Voice – Final Architecture (MVP)" (diagram, kept outside the repo)
- **B**: "Crew Voice · MVP architecture" (diagram, kept outside the repo)
- **Interim draft**: `docs/architecture.md`. It listed four open decisions, all answered in PR #12: **OD-1** (.NET 11, = D-1), **OD-2** (Hangfire, = D-10), **OD-3** (audit write, = D-3) and **OD-4** (role values, = D-2). One point is open: **OD-5**.
- **Rules**: `CLAUDE.md`, `backend/CLAUDE.md`, `.claude/rules/anonymity.md`, `backend-modules.md`, `testing.md` as updated by PR #6 and PR #12. Before that PR they described the older `ARCHITECTURE.md` draft (Users module, anonymous conversations group, participation recorded in `users`).
- **Brief**: the team brief these skills were built from (stateless Identity, Hangfire, atomic participation + staging, separate HMAC secrets, NetArchTest privacy tests)
- **Repo**: `.csproj` files, `infrastructure/docker/postgres/init/01-modules.sh`, `infrastructure/environments/dev`, `.github/workflows/`

When something is decided, move it to **Resolved**, record who decided and when, and update every skill that mentions its ID (`grep -rn "D-<n>" .claude/skills`).

---

## Resolved

| ID | Topic | Resolution | Evidence |
|---|---|---|---|
| D-1 | .NET version (was OD-1, D-1b) | **.NET 11.** Every `.csproj` targets `net11.0`. Do not downgrade. | PR #12 (`CLAUDE.md` "Decisions") |
| D-2 | HR roles (was OD-4) | Three Entra app roles with values **`Employee`**, **`CrewVoice.HR`**, **`CrewVoice.HRAdmin`**. HR Admin has everything HR has, plus read-only access to the audit log. `/api/hr/*` needs HR (HR Admin passes); `/api/admin/*` needs HR Admin. IT assigns roles in Entra, not the app. Role values are defined once, in BuildingBlocks. Whether HR must also hold `Employee` to answer surveys is not stated. | PR #6 (`CLAUDE.md` rule 7), PR #12 |
| D-3 | Audit schema and write (was OD-3, D-3b) | An **`audit`** schema with append-only `audit.hr_action`; HR staff only. `IAuditLog.Record` inserts with **plain SQL on the module's own connection and transaction**. Every module `_app` login has INSERT only (no SELECT, UPDATE, DELETE; a trigger rejects UPDATE and DELETE); the app generates the row id (no `RETURNING`); no module `DbContext` maps the table. HR Admin reads through a separate SELECT-only `audit_app` login. Who creates the table: see OD-5 (open). | PR #12 |
| D-4 | Teams integration, email, reminders | **Not in the MVP.** Email, the Teams bot, reminders and Report a concern wait for a spec. The reminder design in the jobs skill is for later. | PR #6 (`anonymity.md`) |
| D-5 | Schema and login names | Schemas `surveys`, `responses`, `feedback`, `audit`, `hangfire`. Each has `<schema>_owner` (migrations only, deploy step) and `<schema>_app` (runtime, data access only). Identity has none. `crewvoice_admin` is for setup only. `01-modules.sh` and `docker-compose.yml` create exactly these, with default privileges so an owner's tables are usable by its `_app` login, INSERT-only on `audit.hr_action` for the module `_app` logins, and SELECT-only for `audit_app`. | PR #12, `backend-modules.md` |
| D-6 | Users vs Identity | Module **Identity**, stateless, no tables, no `DbContext`. The code scaffold was renamed (`Users` → `Identity`) on branch `refactor/identity-feedback-modules`. | PR #6, B, refactor branch |
| D-7 | Feedback module name | Module **Feedback**, schema `feedback`. Route prefix for employees is a working name (`/api/feedback`). | PR #6, refactor branch |
| D-8 | HR route layout | `/api/hr/*` (HR), `/api/admin/*` (HR Admin). Employee routes: `/api/me`, `/api/surveys/...`, `/api/feedback/...` (working names). | PR #6, B |
| D-9 | Contract method names | `ISurveyCatalog.GetOpenRoundAsync`, `IParticipationKeys.ForRound`, `IOwnerKeys.Current`, `IEmployeeDirectory.CountAsync`, `ICurrentUser.IsInRole` / `.HrActor`, `IAuditLog.Record`, close job `CloseRoundAsync` / `MarkClosedAsync`. **The skills write `ForRoundAsync`, `CurrentAsync` and `CandidatesAsync` for the key calls, because they read secrets and must be async ("async all the way").** Rename them if the team wants the exact words from the rules. | PR #6 |
| D-10 | Hangfire storage (was C-2, D-10) | Background jobs use **Hangfire** with Hangfire.PostgreSql. Arguments carry only ids. Tables live in the `hangfire` schema with `hangfire_owner` and `hangfire_app` logins, so job data never sits in a module schema. How the deploy step installs Hangfire's tables as `hangfire_owner` is not agreed yet. | PR #12 |
| D-13 | Migrations (was D-13) | Run in the **deploy pipeline** as an EF migration bundle under `<module>_owner`, never at app startup. The app runs as `<module>_app`. Local dev runs the same bundle. | PR #12 |
| D-22 | Integration-test database | **Testcontainers**, built from `01-modules.sh`. | PR #12 (`testing.md`) |
| D-12 | BuildingBlocks and Domain | Domain references nothing, or a tiny primitives project, never all of BuildingBlocks. Skills call it `BuildingBlocks.Primitives` (not created yet, name is a proposal). | `backend-modules.md` |
| D-15 | Workflows folder | `.github/workflows/` (exists, `pr-checks.yml`). The empty `.github/workflow/` can be deleted. | Repo |
| D-17 | Package versions | Per-`.csproj` until `Directory.Packages.props` is added | `backend/CLAUDE.md` |
| C-1 | Participation / duplicate prevention | Participation `(round_id, part_key)` with `UNIQUE`, stored **with** the encrypted answer in **one transaction**, deleted at round close. Identity makes `part_key = HMAC(K_part, round_id ‖ oid)`. | PR #6 (`anonymity.md`, `CLAUDE.md` rule 3) |
| C-3 | Feedback access | Every request carries an Entra token; there is **no anonymous endpoint group**. Feedback has no author; My voice uses `owner_index(owner_key)`. | PR #6 |
| C-4 | No employee ID stored | **No employee ID is stored anywhere.** Only HR staff IDs, in `audit.hr_action`. | PR #6 (`CLAUDE.md` rule 1) |
| C-5 | Contracts names | See D-9. | PR #6 |
| C-6 | Unlinkable writes | Answers go to `responses.response_staging` (no key, no timestamp), then are shuffled into `responses.response` at close. | PR #6 |
| C-7 | Results tables | `responses.round_result`; released only after close and only if n ≥ 7. | PR #6 |
| C-8 | Recurring rounds | `part_key` is **per round**, unique per round. | PR #6 |
| C-9 | Encryption granularity | DEK per staging row, re-encrypted under one DEK per round at close; DEK per feedback item. The rules say "a DEK per batch or thread" (compatible). | `anonymity.md` (carried over) |
| R-2 | IaC | Terraform + GitHub Actions | A; `infrastructure/environments/dev` |
| R-3 | Messaging | None: direct in-process calls through Contracts | A, B, Rules |
| R-4 | Minimum group size | n ≥ 7. The skills read it from configuration (`Anonymity:MinimumGroupSize`, default 7); `CLAUDE.md` says "keep the threshold in one named constant". Either works as long as it is one place. | A, B, PR #6 |

---

## Open

| ID | Topic | Why it matters | Skill default until decided |
|---|---|---|---|
| **OD-5** | **Who creates `audit.hr_action`, its trigger and the grants** | No Audit module project exists and no `DbContext` may map the table, so no EF migration set owns it. Interim draft proposal: a plain SQL migration run by the deploy pipeline as `audit_owner`, before the EF bundles. Not approved. | Do not add the table or a migration to the repo. In an integration test, create the table as `audit_owner` in test setup. `01-modules.sh` already sets default privileges so the grants follow. |
| D-11 | DB authentication in Azure | One Managed Identity cannot be several distinct PostgreSQL logins. | Connection string per module role from Key Vault; alternative: one user-assigned MI per module. |
| D-14 | Feedback item date | A: no date on `Item`. B: `item.sent_on (date)`. PR #6 lists `sent_on` among the dates. | Skills include `SentOn` (`DateOnly`). |
| D-16 | MediatR version/licence | MediatR 13+ is commercially licensed; 12.x is Apache-2.0. | Keep the MediatR pattern; pick 12.x, buy a licence, or write a small in-house dispatcher with the same interfaces. |
| D-18 | Who counts as an employee | Eligible count (and later the reminder audience) comes from Graph. | Users assigned the `Employee` app role on the API's enterprise app. |
| D-19 | Retention periods | Participation and staging are deleted at close. Retention of `response`, `round_result`, feedback, job history, App Insights and backups is not specified. | No automatic purge beyond the decided deletions; flag in reviews. |
| D-20 | Rounds closing below the threshold | Results are withheld, but what happens to the encrypted answers? | Keep encrypted, never shown, no partial totals. |
| D-21 | Residual timing risk within one transaction | Rows written in one PostgreSQL transaction share `xmin`. A DBA watching live data can pair `participation`↔`response_staging` (until close) and `owner_index`↔latest `item`. Backups/WAL keep deleted participation for the backup window. | Document as residual risk for the anonymity sign-off; never claim otherwise. |
| D-23 | `Identity` project layout | `backend-modules.md` says Identity has no `Domain` data model and no `DbContext`, and to confirm its layout before creating it. The refactor branch keeps all five projects (empty) and the architecture tests forbid EF/Npgsql in Identity. | Five projects, no persistence. |
| D-24 | Commit and PR scopes | **Resolved:** `pr-checks.yml`, the commit guidelines and `CONTRIBUTING.md` allow `identity`, `surveys`, `responses`, `feedback`, `audit`, `blocks`, ... | Use the new scopes. |

