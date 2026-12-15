---
paths:
  - "backend/**/*.cs"
  - "backend/**/*.csproj"
  - "backend/**/Directory.*.props"
---

# Backend module rules

Layout per module: `<M>.Contracts`, `<M>.Api`, `<M>.Application`,
`<M>.Domain`, `<M>.Infrastructure`. Modules: Users, Surveys, Responses
(scaffolded) and Conversations (not scaffolded yet).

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
- `BuildingBlocks` references no module.
- `Host` wires everything together and holds no business logic. It is the
  one allowed exception: it references each module's `Api` and
  `Infrastructure` for DI registration, and nothing else from a module.
- Every project has an assembly marker (for example `AssemblyReference.cs`)
  so architecture tests can load it.
- Each module registers itself through one extension method (for example
  `AddUsersModule()`) that `Host` calls.

## Data

- One `DbContext` per module, mapping only that module's schema (`users`,
  `surveys`, `responses`, `conversations`). Set the default schema.
- Several `DbContext`s share one database, so each must keep its
  `__EFMigrationsHistory` table in its own module schema, or the migration
  histories collide.
- One migration set per module. Never edit a migration that has been merged.
- No cross-schema foreign keys, joins or navigation properties. An ID that
  points into another schema is a plain `uuid` column, validated in
  application code.
- Connection strings use the module's own role (`users_app`, ...), never the
  admin login (`crewvoice_admin`).
- Which login runs migrations is not decided (module roles own their schemas,
  so they could). Ask before wiring it.
- Never use `EnableSensitiveDataLogging`. CI greps for it.

## Code

- Use the BuildingBlocks clock and ID helpers (date-only timestamps, UUIDv4).
  Do not call `DateTime.UtcNow` directly for anonymous data.
- Background jobs are hosted services that take a Postgres advisory lock so
  each runs once. Job arguments never carry content.
- A Contracts method never takes or returns both an identity and response or
  message content (see `anonymity.md`).
- Async all the way, pass `CancellationToken`.

Proposed conventions (not decided in the architecture docs; change if the
team disagrees):

- Minimal API endpoints with `TypedResults`, `ProblemDetails` for errors.
- Sealed classes, records for DTOs, primary constructors.
