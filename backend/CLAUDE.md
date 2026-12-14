# Backend

.NET modular monolith. Solution: `CrewVoice.slnx`. Target framework is set in
each `.csproj` (currently `net11.0`; the architecture review recommends
.NET 10 LTS, so check before upgrading or downgrading).

```text
src/Host/            one app: endpoints, DI wiring, hosted jobs
src/BuildingBlocks/  auth, anonymity guard, crypto, logging, jobs, clock/IDs
src/Modules/<M>/     <M>.Contracts | Api | Application | Domain | Infrastructure
tests/ArchitectureTests   NetArchTest module rules (run in CI)
tests/IntegrationTests    real PostgreSQL, schema and role checks
```

- Rules: `.claude/rules/backend-modules.md`, `anonymity.md`, `testing.md`.
- Build and test: `dotnet build CrewVoice.slnx`, `dotnet test CrewVoice.slnx`.
- Migrations are per module, in that module's `Infrastructure` project. Never
  edit a merged migration. The architecture plans EF migrations per module in
  CI/CD (`docs/local/ARCHITECTURE.md` §8); which login runs them is not
  decided yet, so ask before wiring it.
- Cross-module calls go through `Contracts` interfaces registered in DI:
  `IParticipation`, `ISurveyCatalog`, `IHrDirectory`.
- Background jobs are hosted services that take a Postgres advisory lock.
- Packages: central management in `Directory.Packages.props` once added.
