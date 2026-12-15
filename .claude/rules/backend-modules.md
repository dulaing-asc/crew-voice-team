---
paths:
  - "backend/**/*.cs"
  - "backend/**/*.csproj"
  - "backend/**/Directory.*.props"
---

# Backend module rules

Modules per the newest diagram: **Identity** (stateless, no database),
**Surveys**, **Responses**, **Feedback**, plus the **audit** schema.
All four modules are scaffolded (five empty projects each). The audit schema
has no module code yet. Make structural changes in small pull requests.

Layout for a data module: `<M>.Contracts`, `<M>.Api`, `<M>.Application`,
`<M>.Domain`, `<M>.Infrastructure`. Identity has no `Domain` data model and no
`Infrastructure` `DbContext`. The five empty projects are kept for now.

## Project references

Target rules. They are meant to be enforced by NetArchTest in
`backend/tests/ArchitectureTests`, but that project only holds a placeholder
test today. Add the tests when you add or change a rule.

- `Contracts` references nothing. It never references `Domain` and exposes no
  domain entities: interfaces and plain DTOs only.
- `Domain` references nothing today. Keep it that way. If it needs shared
  primitives, add a tiny primitives project, not all of `BuildingBlocks`
  (auth, crypto and logging do not belong in Domain).
- `Application` references its own `Domain` and `Contracts`, and other
  modules' `Contracts` only.
- `Infrastructure` references its own `Application` and `Domain`.
- `Api` references its own `Application` (and `Contracts` if it needs them).
- No module project references another module's `Api`, `Application`,
  `Domain` or `Infrastructure`.
- Every module may call Identity (`ICurrentUser`) and `BuildingBlocks`
  (`IAuditLog`) through their Contracts or interfaces.
- `BuildingBlocks` references no module.
- `Host` wires everything together and holds no business logic. It is the
  one allowed exception: it references each module's `Api` and
  `Infrastructure` for DI registration, and nothing else from a module.
- Every project has an assembly marker (for example `AssemblyReference.cs`)
  so architecture tests can load it.
- Each module registers itself through one extension method (for example
  `AddSurveysModule()`) that `Host` calls.

Module calls (through Contracts only):

- Responses → Surveys: `ISurveyCatalog.GetOpenRoundAsync(roundId)`
- Responses → Identity: `IParticipationKeys.ForRound(roundId)`
- Feedback → Identity: `IOwnerKeys.Current()`
- Surveys → Identity: `IEmployeeDirectory.CountAsync()`
- Every module → Identity: `ICurrentUser.IsInRole()`, `ICurrentUser.HrActor`
- Every module → BuildingBlocks: `IAuditLog.Record(action, target)`
- Close job → Responses, Surveys: `CloseRoundAsync`, `MarkClosedAsync`

## Data

- One schema and one login per module: `surveys`, `responses`, `feedback`,
  `audit`. One `DbContext` per data module, mapping only its own schema. Set
  the default schema. Identity has none.
- Several `DbContext`s share one database, so each must keep its
  `__EFMigrationsHistory` table in its own schema, or the migration histories
  collide.
- One migration set per module. Never edit a migration that has been merged.
- No cross-schema foreign keys, joins or navigation properties. An ID that
  points into another schema is a plain `uuid` column, validated in
  application code.
- Each schema has two logins: `<module>_owner` (owns the schema, used only by
  the migration bundle) and `<module>_app` (runtime, data access only, via
  default privileges). Connection strings in app config use `<module>_app`,
  never `_owner` and never the admin login (`crewvoice_admin`).
- Migrations run in the deploy pipeline as an EF migration bundle, never at
  app startup. This keeps schema-changing rights out of the running app.
- **Audit write.** `IAuditLog.Record` (BuildingBlocks) inserts into
  `audit.hr_action` with plain SQL on the module's own connection and
  transaction, so the row commits or rolls back with the HR action. Every
  `<module>_app` login has INSERT-only on `audit.hr_action`; a trigger rejects
  UPDATE and DELETE. The app generates the row ID (no `RETURNING`). No module
  `DbContext` maps the audit table. HR Admin reads the log through a separate
  SELECT-only `audit_app` login.
- Never use `EnableSensitiveDataLogging`.

## Code

- Use the BuildingBlocks clock and ID helpers. Employee data uses dates only,
  never timestamps. Do not call `DateTime.UtcNow` directly for it.
- Background jobs: open rounds and close rounds (shuffle answers, delete
  participation, release results if n ≥ 7). They run on Hangfire. Hangfire
  stores job arguments in its own tables, so pass only an ID such as
  `roundId`, never identifiers or content. Hangfire uses its own `hangfire`
  schema with `hangfire_owner` (installs the schema in the deploy step) and
  `hangfire_app` (runtime) logins.
- A Contracts method never takes or returns both an employee identity and
  content (see `anonymity.md`).
- Async all the way, pass `CancellationToken`.

Conventions:

- Minimal API endpoints with `TypedResults`, `ProblemDetails` for errors.
- Sealed classes, records for DTOs, primary constructors.
