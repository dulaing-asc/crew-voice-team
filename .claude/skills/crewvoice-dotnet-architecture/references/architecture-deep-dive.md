# Crew Voice Architecture — Deep Dive

---

## 1. Layer dependency rules (strictly enforced by NetArchTest)

```
<Module>.Api            →  <Module>.Application  →  <Module>.Domain
<Module>.Infrastructure →  <Module>.Application + <Module>.Domain + BuildingBlocks
<Module>.Application    →  <Module>.Contracts (implements) + <Other>.Contracts (calls) + BuildingBlocks
<Module>.Domain         →  nothing, or the tiny primitives project (never all of BuildingBlocks)
<Module>.Contracts      →  (no project references)
Host                    →  all <Module>.Api + <Module>.Infrastructure + BuildingBlocks
```

These match the existing `.csproj` references in `backend/src/Modules/*` and `.claude/rules/backend-modules.md`. Cross-module references are added only when a module starts calling another (e.g. `Responses.Application` → `Surveys.Contracts`).

**Cross-module rules:**
- Application or Infrastructure of module A **may** reference module B's `Contracts` project.
- Module A must **never** reference module B's `Api`, `Application`, `Domain` or `Infrastructure`.
- No `DbContext` maps a table in another module's schema. The HR audit table (`audit.hr_action`) is written through `IAuditLog` with plain SQL on the module's own connection, and no `DbContext` maps it (decided, OD-3).
- `Contracts` types are interfaces and immutable DTO records only: no EF entities, no domain types, no `HttpContext`.

---

## 2. BuildingBlocks (shared kernel)

`backend/src/BuildingBlocks/BuildingBlocks.csproj` holds auth, crypto, logging, jobs, clock/ID helpers and the CQRS abstractions. Domain projects must not reference it (rule in `backend-modules.md`), so domain primitives go into a **tiny separate primitives project**. This skill set calls it `BuildingBlocks.Primitives` (`backend/src/BuildingBlocks.Primitives/`); it does not exist yet and the name is a proposal.

```
BuildingBlocks.Primitives (project, no package references; Domain may reference it)
  ├── Entity<TKey>              → Id + equality. NO timestamps, NO identity fields, NO domain events
  ├── IAuditable                → opt-in CreatedOn/UpdatedOn for HR-managed configuration (e.g. Survey)
  ├── IAnonymousEntity          → marker: no timestamps, no identity, random (v4) ids, checked by tests
  └── Results/ Result, Result<T>, Error, ErrorType

BuildingBlocks (existing project)
BuildingBlocks.Application
  ├── Messaging/ ICommand, ICommand<T>, IQuery<T>, ICommandHandler<...>, IQueryHandler<...>
  ├── Persistence/ IUnitOfWork, IRepository<TEntity,TKey>
  ├── Behaviors/ ValidationBehavior, RequestLoggingBehavior (type name + outcome only, never payloads)
  ├── Audit/ IAuditLog, AuditAction, IHrActorAccessor (implemented by Identity)
  ├── Time/ IClock (Today: DateOnly, UtcNow for HR-only data), IIdGenerator (UUIDv4)
  ├── Anonymity/ AnonymityOptions (MinimumGroupSize from configuration, default 7)
  └── Extensions/ AddApplication(params Assembly[])

BuildingBlocks.Infrastructure
  ├── Persistence/ BaseDbContext, BaseRepository<TEntity,TKey,TContext>, DbSchemas, PostgresAdvisoryLock
  ├── Cryptography/ IEnvelopeCipher, EnvelopeCipher, KeyVault adapters (see crewvoice-dotnet-cryptography)
  ├── Audit/ AuditBuffer, HrActionRecord (see crewvoice-dotnet-audit-observability)
  └── Observability/ AddCrewVoiceTelemetry, scrubbing processors

BuildingBlocks.Api
  ├── ResultExtensions (Result → ProblemDetails, no input echo)
  └── Authorization/ Policies (Employee, Hr)
```

---

## 3. Data model (from the architecture diagrams)

Schema names are the ones `infrastructure/docker/postgres/init/01-modules.sh` creates: `surveys`, `responses`, `feedback` (diagram A's `svc_*` names are superseded, D-5). Use the constants in `DbSchemas`, never string literals.

### Surveys schema
| Table | Key columns |
|---|---|
| `survey` | `survey_id` (PK), `title`, `description`, `kind` (OneTime/Recurring), `rating_scale`, `short_link` (slug) |
| `survey_version` | `version_id` (PK), `survey_id`, `version_no`, `change_note` |
| `question` | `question_id` (PK), `version_id`, `question_key`, `type`, `text`, `order`, `rating_scale` |
| `question_option` | `option_id` (PK), `question_id`, `text`, `option_order` |
| `round` | `round_id` (PK), `survey_id`, `version_id`, `round_no`, `opens_on` (date), `closes_on` (date), `state` (Scheduled/Open/Closing/Closed), `eligible_employee_count` |

### Responses schema (all anonymous)
| Table | Key columns | Notes |
|---|---|---|
| `participation` | `round_id`, `part_key` (bytea HMAC), `key_version`; **UNIQUE (round_id, part_key)** | Temporary; deleted at close |
| `response_staging` | `id` (random UUIDv4), `round_id`, `encrypted_payload` | No key, no time; deleted at close |
| `response` | `response_id` (random UUIDv4), `round_id`, `encrypted_payload` | Shuffled at close; no key, no time |
| `round_result` | `round_id` (PK), `response_count`, `aggregate_results` (jsonb) | Shown only if `response_count ≥ MinimumGroupSize` (configured, 7) |

### Feedback schema (feedback; all anonymous)
| Table | Key columns | Notes |
|---|---|---|
| `item` | `item_id` (random UUIDv4), `type` (Question/Idea/Comment), `sent_on` (date — see D-14), `encrypted_text`, `hr_opened_on` (date), `hr_unread`, `pinned`, `topic_id` | No author column |
| `reply` | `reply_id`, `item_id` (**unique** — one reply per item), `encrypted_text`, `replied_on` (date), `owner_read` | |
| `owner_index` | `owner_key` (PK, bytea HMAC), `encrypted_item_ids`, `key_version` | Lets the owner list their items; nobody can group items by person |
| `topic` | `topic_id` (PK), `name` | |

### Identity
No tables. Employee list and count come from Microsoft Graph at request/job time and are never stored. The dev init script creates no `users` schema or role.

### HR audit log
`hr_action`: `hr_oid`, `hr_name`, `action`, `target`, `performed_at`. Append-only, written in the same transaction as the HR action, never employee data. Lives in the `audit` schema; the module's `_app` login has INSERT only (OD-3). Who creates the table is open (OD-5).

---

## 4. Database roles and grants

Two logins per schema, created by `infrastructure/docker/postgres/init/01-modules.sh` for local dev, for `surveys`, `responses`, `feedback`, `audit` and `hangfire`: `<schema>_owner` (owns the schema; used only by the migration bundle in the deploy pipeline) and `<schema>_app` (the running app, data access only). Identity has none. `search_path` is set to the schema for both. `crewvoice_admin` is for setup only and never appears in an app connection string.

- Each module's `DbContext` uses its own connection string (`ConnectionStrings:Surveys`, `:Responses`, `:Feedback`) with its own role.
- Migrations run in the deploy pipeline as `<module>_owner`, never at app startup (decided, PR #12). The app runs as `<module>_app` and has no DDL rights.
- Default privileges give each `_app` login SELECT, INSERT, UPDATE, DELETE on tables its owner creates. Tightening per table (e.g. no `UPDATE` on `responses.response`) is a new grant in the migration, not a new login.
- On `audit`, the `surveys_app`, `responses_app` and `feedback_app` logins get INSERT only, and `audit_app` gets SELECT only (HR Admin reads the log).
- How module roles authenticate in Azure (password in Key Vault vs one user-assigned managed identity per module) is open decision D-11.
- This is a guard against mistakes inside one process, not a wall between modules: the NetArchTest rules do the rest.

---

## 5. Request flows

### 5.1 Employee submits a survey (synchronous, one transaction)

```
POST /api/surveys/{surveyId}/rounds/{roundId}/responses   (Entra JWT, Employee role)
  └─ Responses.Api → SubmitResponseCommand (MediatR)
      1. ISurveyCatalog.GetOpenRoundAsync(roundId)            → Surveys: round open? questions
      2. Validate answers against questions
      3. IParticipationKeys.ForRoundAsync(roundId)   → Identity: HMAC(K_part, roundId ‖ oid)
      4. IEnvelopeCipher.EncryptAsync(padded answers)         → BuildingBlocks crypto
      5. BEGIN; pg_advisory_xact_lock(round); re-check round open;
         EXISTS participation? → 409 Conflict
         INSERT participation(round_id, part_key, key_version)
         INSERT response_staging(random id, round_id, encrypted_payload)
         COMMIT                                                (one Responses transaction)
  └─ 204 No Content — no ids, no keys in the response
```

Identity is used only in step 3, inside the Identity module. Responses never sees the `oid`.

### 5.2 Round lifecycle (Hangfire)

```
OpenDueRoundsJob (Surveys, daily)     → round.Open(IEmployeeDirectory.CountAsync())
CloseDueRoundsJob (Host, hourly)      → enqueue CloseRoundJob(roundId) per due round
CloseRoundJob(roundId) (Host)
  1. IRoundLifecycle.BeginClosingAsync(roundId)  → Surveys: state Open → Closing (submissions now rejected)
  2. IRoundCloser.CloseRoundAsync(roundId)       → Responses, ONE transaction:
       decrypt staging → compute results → insert shuffled responses (new random ids)
       → delete staging → delete participation → insert round_result(n)
  3. IRoundLifecycle.MarkClosedAsync(roundId)    → Surveys: Closing → Closed
  Every step is idempotent; Hangfire retries the whole job.
```

### 5.3 Employee sends feedback / opens My voice

```
POST /api/feedback (Employee)
  1. IOwnerKeys.CurrentAsync()       → HMAC(K_owner, oid)
  2. Encrypt text; INSERT item (no author)
  3. Load owner_index by owner_key (concurrency token) → decrypt ids → add → re-encrypt → upsert
  4. SaveChanges (one transaction)

GET /api/feedback/mine (Employee)
  owner_key → owner_index → decrypt ids → load items + replies → decrypt → return
  An item id not in the caller's index → 404 (never 403, never a hint it exists)
```

### 5.4 HR reads results

```
GET /api/hr/surveys/{surveyId}/results?roundId=... (HR)
  round_result where response_count >= MinimumGroupSize → totals + shuffled written answers
  otherwise → 200 with "not enough answers" state, no partial numbers
```

HR routes are under `/api/hr/*`, HR Admin routes under `/api/admin/*` (D-8, resolved). Employee route names are working names.

---

## 6. Technology stack

| Concern | Choice | Notes |
|---|---|---|
| Runtime | .NET 11 (`net11.0`) | Every `.csproj` and `Microsoft.AspNetCore.OpenApi 11.0.1`; `backend/CLAUDE.md` asks to check before changing (D-1) |
| API | ASP.NET Core Minimal APIs | Route groups + policies |
| CQRS | MediatR | Version/licence choice is D-16 |
| Validation | FluentValidation | Via `ValidationBehavior` |
| Mapping | Manual projection (Mapster optional) | DTOs are small; never map anonymous entities wholesale |
| ORM | EF Core + Npgsql | One DbContext and migration set per module |
| Database | Azure Database for PostgreSQL Flexible Server | Schema + role per module |
| Auth | Microsoft Entra ID (Microsoft.Identity.Web), app roles | MSAL in the two React portals |
| Directory | Microsoft Graph SDK | Employee list and count |
| Secrets/keys | Azure Key Vault + Managed Identity | Azure.Security.KeyVault.Keys/Secrets, Azure.Identity |
| Jobs | Hangfire (+ Hangfire.PostgreSql) | Storage schema is D-10 |
| Telemetry | Application Insights via Azure Monitor OpenTelemetry | Errors only, scrubbed |
| Tests | xUnit, NetArchTest.Rules, WebApplicationFactory, real PostgreSQL via Testcontainers | See `crewvoice-dotnet-testing` |
| IaC | Terraform (azurerm; azuread for app roles) | `infrastructure/environments/<env>` |
| CI/CD | GitHub Actions | Build, test, privacy checks, terraform plan/apply, deploy |

Package versions are pinned per `.csproj` until `Directory.Packages.props` is added (`backend/CLAUDE.md`, D-17).

---

## 7. Infrastructure (Terraform) — what the code expects

| Resource | Expectation from the app |
|---|---|
| App Service (Linux, .NET 11) | System-assigned (or user-assigned) Managed Identity; ARR affinity off; HTTP logging off |
| PostgreSQL Flexible Server | One database; schemas + roles per module; `log_error_verbosity = TERSE` so unique-violation details (which contain key values) never reach server logs |
| Key Vault (RBAC) | App identity: *Key Vault Crypto User* on KEKs (wrap/unwrap), *Key Vault Secrets User* on HMAC secrets; no human has unwrap/get in prod |
| Application Insights | Default IP masking kept; workspace-based |
| Entra ID (azuread provider) | API app registration with app roles (roles Employee, HR, HR Admin; values `Employee`, `CrewVoice.HR`, `CrewVoice.HRAdmin`, D-2), SPA registrations for the two portals |

The skills never edit `infrastructure/`; they describe what infrastructure changes a feature needs so they can be raised separately.

---

## 8. Why a modular monolith here

- Small team: one deploy, one bill, one thing to monitor.
- Clear module lines keep the "who" (Identity) away from the "what" (Responses, Feedback); a module can be extracted later because its Contracts are already its API.
- Direct calls instead of a broker: every cross-module step in Crew Voice is synchronous and within one request or one job, so a broker adds failure modes without benefit.

**Revisit when** a module needs independent scaling or deployment, or the team grows past the point where one deployable slows it down.
