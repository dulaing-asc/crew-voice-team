---
name: crewvoice-dotnet-testing
description: Use this skill when the user asks to "write tests", "add a unit test", "add an integration test", "test an endpoint", "API test", "architecture test", "NetArchTest", "module boundary test", "privacy test", "anonymity test", "test duplicate submission", "test the close-round job", "test logs don't leak", "Testcontainers", "WebApplicationFactory", "test data", or asks how testing works in the Crew Voice backend. Complements the test-writer agent and .claude/rules/testing.md.
---

# Testing: Unit, Integration, API, Architecture and Anonymity

Crew Voice tests prove two things: features meet their acceptance criteria, and the anonymity design can't regress silently. Projects already exist: `backend/tests/UnitTests`, `IntegrationTests`, `ArchitectureTests` (xUnit 2.9.3, NetArchTest.Rules 1.3.2, each with a placeholder `UnitTest1` to delete when the first real test lands).

Load `references/testing-patterns.md` for:

1. **Conventions**: naming, AC traits, determinism, synthetic data (from `.claude/rules/testing.md`)
2. **Unit tests**: domain and handlers with fakes
3. **Integration tests**: real PostgreSQL built by `01-modules.sh`, module roles, WebApplicationFactory, test auth, fake crypto
4. **Architecture tests**: NetArchTest module and layer rules
5. **Contracts privacy test**: reflection over every `*.Contracts`
6. **Anonymity/privacy tests**: schema scan, role isolation, atomic submit, duplicates per round, close-round, ownership, thresholds, logs, response bodies
7. **API tests**: status codes, auth, ProblemDetails
8. **Job tests**
9. **CI**

## How to use

1. Load `references/testing-patterns.md`.
2. For a feature: one test per acceptance criterion, tagged `[Trait("AC", "NNN-ACn")]` (the id must exist in `docs/specs/`). Write them first.
3. Add the negative/privacy tests for every area the change touches (§6 table).
4. When a module rule changes, add or update the architecture test in the same PR.
5. Run `dotnet test backend/CrewVoice.slnx`.

The `test-writer` agent (`.claude/agents/test-writer.md`) can draft tests; this skill provides the patterns it should follow.

## Alignment with the rules

`.claude/rules/testing.md` (PR #6) lists the same privacy tests as this skill: role isolation, no employee ID stored, Contracts shape, unlinkable answers, results gate, feedback has no author, audit log, access control (401/403), logs and telemetry, no `EnableSensitiveDataLogging`. This skill adds how to write them. The integration database comes from `01-modules.sh`, which creates the schemas and the `_owner` and `_app` logins (five schemas, including `hangfire`).
