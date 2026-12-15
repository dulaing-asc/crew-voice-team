---
paths:
  - "backend/tests/**"
  - "frontend/**/*.spec.ts"
  - "frontend/**/e2e/**"
---

# Testing rules

## Projects

| Project | For | Notes |
| --- | --- | --- |
| `UnitTests` | Domain and Application logic | No database, no network |
| `ArchitectureTests` | Module reference rules (NetArchTest) | See `backend-modules.md` |
| `IntegrationTests` | Endpoints, EF, schemas, roles | Real PostgreSQL |
| Playwright (frontend) | End-to-end and the privacy suite | CI-required |

Today each backend project holds only a placeholder `UnitTest1`. Delete the
placeholder when you add the first real test. `ArchitectureTests` does not
enforce anything yet: add the rule tests when you add or change a rule in
`backend-modules.md`.

## General

- xUnit. Name tests `Method_Scenario_Expected`. Arrange / Act / Assert.
- Every acceptance criterion of an **Approved** spec has at least one test.
  Tag it with the spec and criterion, for example
  `[Trait("AC", "001-AC2")]`. The ID must exist in `docs/specs/`.
- Tests are deterministic: use a fake clock (date-only timestamps) and a
  seeded random source (shuffling, UUIDs where order matters).
- Synthetic data only, including fixtures and snapshots. Do not print test
  content, tokens or connection strings to the CI log.

## Integration tests

- Use a real PostgreSQL, not an in-memory provider, so schema and role limits
  are real.
- The database must be built by the same script as local dev
  (`infrastructure/docker/postgres/init/01-modules.sh`), so the four schemas
  and four module roles exist. Which runner provides it (Testcontainers or the
  compose database) is not decided; Testcontainers is recommended because it
  never touches local data. It needs a package added to `IntegrationTests`.
- Connect as the module's own role (`users_app`, ...). Use `crewvoice_admin`
  only in setup. Never wipe a shared database.

## Privacy tests (negative tests, required)

These protect the anonymity design. A change that weakens one needs the
`privacy-review` label.

- **Role isolation**: each module role is refused on every other schema
  (`users_app` cannot read `responses`, and so on).
- **No employee `oid` outside `users`**: a schema scan finds no `oid` column in
  `surveys`, `responses` or `conversations`, and no cross-schema foreign keys.
  HR `oid` columns in `conversations` are the allowed exception.
- **Contracts shape**: a reflection test fails if any Contracts method takes or
  returns both an identity and response or message content.
- **Unlinkability**: submitting a response leaves nothing that links it to the
  participant. Rows carry no per-row timestamp and are not stored in
  submission order (test shuffling with a fixed seed).
- **Anonymous group**: an `Authorization` header is rejected with 400, and
  the API sets no cookies.
- **Logs and telemetry**: captured output contains no `oid`, email, access
  code, answer or message text, on normal and error paths, including
  exception messages.
- **Suppression**: results below the cohort threshold are hidden, and
  overlapping cohorts cannot be combined to isolate fewer people than the
  threshold (differencing).
- **No `EnableSensitiveDataLogging`** anywhere in the code (the same grep CI
  runs).
- **End-to-end** (Playwright): the anonymous-flow test runs through the real
  host, then checks telemetry for leaked identifiers.
