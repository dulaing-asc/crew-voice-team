---
paths:
  - "backend/**/*.cs"
  - "backend/**/*.csproj"
---

# Backend module rules

Layout per module: `<M>.Contracts`, `<M>.Api`, `<M>.Application`,
`<M>.Domain`, `<M>.Infrastructure`.

Allowed references (checked by NetArchTest in `backend/tests/ArchitectureTests`):

- `Domain` references nothing but `BuildingBlocks` primitives.
- `Application` references `Domain`, `Contracts` of its own module, and
  other modules' `Contracts` only.
- `Infrastructure` references `Application`, `Domain`, and its own
  `Contracts`.
- `Api` references `Application` and `Contracts`.
- No project references another module's `Api`, `Application`, `Domain` or
  `Infrastructure`.
- `BuildingBlocks` references no module.
- `Host` wires everything together and holds no business logic.

Data:

- One `DbContext` per module, mapping only that module's schema
  (`users`, `surveys`, `responses`, `conversations`). No cross-schema
  foreign keys or joins.
- One migration set per module. Never edit a migration that has been merged.
- Connection strings use the module's own role (`users_app`, ...), never the
  admin login.

Code:

- Minimal API endpoints, `TypedResults`, `ProblemDetails` for errors.
- Async all the way, pass `CancellationToken`.
- Prefer sealed classes, records for DTOs, primary constructors.
