---
paths:
  - "backend/tests/**"
---

# Testing rules

- xUnit. Name tests `Method_Scenario_Expected`. Arrange / Act / Assert.
- Every spec acceptance criterion has at least one test. Put the criterion ID
  in the test name or a trait, for example `[Trait("AC", "001-AC2")]`.
- `ArchitectureTests` (NetArchTest) enforce the module reference rules.
  Add a rule there when you add a rule to `backend-modules.md`.
- `IntegrationTests` use a real PostgreSQL (Testcontainers or the compose
  database), not an in-memory provider, so schema and role limits are real.
- Include negative privacy tests: a module role cannot read another schema;
  anonymous endpoints reject an `Authorization` header; results below the
  threshold are suppressed.
- Synthetic data only.
