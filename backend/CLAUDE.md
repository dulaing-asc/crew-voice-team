# Backend

ASP.NET Core modular monolith. Solution: `CrewVoice.slnx`.

Target framework is .NET 11 (`net11.0` in each `.csproj`). This is decided.
Do not downgrade it.

```text
src/Host/            one app: endpoints, DI wiring, background jobs
src/BuildingBlocks/  auth, crypto, logging, jobs, clock/IDs, IAuditLog
src/Modules/<M>/     <M>.Contracts | Api | Application | Domain | Infrastructure
tests/UnitTests           domain and application logic
tests/ArchitectureTests   NetArchTest module rules (run in CI)
tests/IntegrationTests    real PostgreSQL, schema and role checks
```

## Modules

**Identity** (stateless, no database), **Surveys**, **Responses**,
**Feedback**, and an **audit** schema. All four modules are scaffolded as five
empty projects each; Identity has no `DbContext` and an architecture test
forbids a database package there. The audit schema has no module code yet;
`IAuditLog` in BuildingBlocks writes to it (see below).

## Rules and commands

- Rules: `.claude/rules/backend-modules.md`, `anonymity.md`, `testing.md`.
- Build and test: `dotnet build CrewVoice.slnx`, `dotnet test CrewVoice.slnx`.
- Cross-module calls go through `Contracts` interfaces registered in DI:
  `ISurveyCatalog`, `IParticipationKeys`, `IOwnerKeys`, `IEmployeeDirectory`,
  `ICurrentUser`, `IAuditLog`. The full list is in `backend-modules.md`.
- Migrations are per module, in that module's `Infrastructure` project, with
  the history table in the module's own schema. Never edit a merged migration.
  They run in the deploy pipeline as an EF migration bundle, never at app
  startup, using the schema's `<module>_owner` login. The app runs as
  `<module>_app` (data access only). Local dev runs the same bundle.
- Background jobs: open rounds, close rounds (shuffle answers, delete
  participation, release results if n ≥ 7). Hangfire runs them. Hangfire
  stores job arguments in its own tables, so pass only an ID such as
  `roundId`, never identifiers or content. Hangfire uses its own `hangfire`
  schema with its own `hangfire_owner` (installs the schema in the deploy
  step) and `hangfire_app` (runtime) logins.
- Audit: `IAuditLog.Record` inserts into `audit.hr_action` on the module's own
  connection and transaction, so the row commits with the HR action. See
  `backend-modules.md`.
- Packages: central management in `Directory.Packages.props` once added.
