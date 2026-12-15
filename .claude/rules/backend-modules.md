---
paths:
  - "backend/**/*.cs"
  - "backend/**/*.csproj"
  - "backend/**/Directory.*.props"
---

# Backend module rules

Modules per the newest diagram: **Identity** (stateless, no database),
**Surveys**, **Responses**, **Feedback**, plus the **audit** schema.
The scaffold still has Users, Surveys and Responses; Identity and Feedback
are not scaffolded yet. Ask before renaming or restructuring.

Layout for a data module: `<M>.Contracts`, `<M>.Api`, `<M>.Application`,
`<M>.Domain`, `<M>.Infrastructure`. Identity has no `Domain` data model and no
`Infrastructure` `DbContext`; confirm its project layout before creating it.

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
- Connection strings use the module's own role, never the admin login
  (`crewvoice_admin`).
- **Open question: the audit write.** `IAuditLog.Record` must run in the
  same transaction as the HR action, but each module's login is limited to
  its own schema and no `DbContext` may map another schema. Options: grant
  each module role INSERT-only on `audit.hr_action`, or have the module
  write the audit row through its own connection. Decide before wiring it.
- Which login runs migrations is not decided. Ask before wiring it.
- Never use `EnableSensitiveDataLogging`.

## Code

- Use the BuildingBlocks clock and ID helpers. Employee data uses dates only,
  never timestamps. Do not call `DateTime.UtcNow` directly for it.
- Background jobs: open rounds and close rounds (shuffle answers, delete
  participation, release results if n ≥ 7). Whether they are hosted services
  or Hangfire is not decided (see root `CLAUDE.md`). Job arguments never
  carry content.
- A Contracts method never takes or returns both an employee identity and
  content (see `anonymity.md`).
- Async all the way, pass `CancellationToken`.

Proposed conventions (not decided in the architecture docs; change if the
team disagrees):

- Minimal API endpoints with `TypedResults`, `ProblemDetails` for errors.
- Sealed classes, records for DTOs, primary constructors.
