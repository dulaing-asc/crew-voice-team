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
- Tests are deterministic: use a fake clock (dates only for employee data)
  and a seeded random source (shuffling, key generation where order matters).
- Synthetic data only, including fixtures and snapshots. Do not print test
  content, tokens or connection strings to the CI log.

## Integration tests

- Use a real PostgreSQL, not an in-memory provider, so schema and role limits
  are real.
- The database must be built by the same script as local dev
  (`infrastructure/docker/postgres/init/01-modules.sh`), so every module's
  schema and role exists. That script still creates the older `users` and
  `conversations` schemas; update it to the new module set first. Which
  runner provides the database (Testcontainers or the compose database) is
  not decided; Testcontainers is recommended because it never touches local
  data. It needs a package added to `IntegrationTests`.
- Connect as the module's own role. Use `crewvoice_admin` only in setup.
  Never wipe a shared database.
- Use test tokens with the Employee, HR and HR Admin roles. Never real Entra
  tokens.

## Privacy tests (negative tests, required)

These protect the anonymity design. A change that weakens one needs the
`privacy-review` label.

- **Role isolation**: each module role is refused on every other schema
  (the `surveys` role cannot read `responses`, and so on).
- **No employee ID stored**: a schema scan finds no employee ID column in any
  schema. The only ID columns are `audit.hr_action.hr_oid` and `hr_name`.
  No cross-schema foreign keys.
- **Contracts shape**: a reflection test fails if any Contracts method takes or
  returns both an employee identity and content.
- **Answers are unlinkable**: `responses.response_staging` and
  `responses.response` have no key and no timestamp column. After a round
  closes, `responses.participation` has no rows for that round, and the saved
  answers are shuffled (use a fixed seed).
- **Results gate**: nothing is returned before the round closes, and nothing
  when n < 7. Overlapping cohorts cannot be combined to isolate fewer people
  than the threshold (differencing).
- **Feedback has no author**: no author column on `feedback.item`, and My
  voice returns only the caller's items.
- **Audit log**: HR actions write a row in the same transaction (a failed
  action leaves no row, a successful one leaves exactly one). Update and
  delete on `audit.hr_action` are refused for every module role. No employee
  data appears in it.
- **Access control**: every endpoint returns 401 without a token. An Employee
  gets 403 on `/api/hr/*` and `/api/admin/*`. HR gets 403 on `/api/admin/*`.
- **Logs and telemetry**: captured output contains no employee ID, email,
  `part_key`, `owner_key`, answer or feedback text, on normal and error paths,
  including exception messages.
- **No `EnableSensitiveDataLogging`** anywhere in the code (the same grep CI
  runs).
- **End-to-end** (Playwright): submit a survey and send feedback through the
  real host, then check telemetry and the database for leaked identifiers.
