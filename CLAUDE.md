# Crew Voice

Ascentic's internal feedback and survey platform. Employees send questions,
ideas and concerns, answer surveys and see replies. HR collects, groups and
tracks them. **Protecting employee identity is the central design constraint.**
MVP due 31 Dec 2026.

Read first: `README.md`, `docs/local/ARCHITECTURE.md` (draft, under review),
`docs/local/Crew voice architecture meeting summary.md` (newer than the
architecture doc where they differ), `CONTRIBUTING.md`.

## Architecture in one paragraph

Modular monolith: one .NET API + one React SPA, one PostgreSQL database with
one schema per module. Modules: `users`, `surveys`, `responses`,
`conversations`. Each module has five projects: `Contracts`, `Api`,
`Application`, `Domain`, `Infrastructure` (Clean Architecture). Modules call
each other in-process, only through `Contracts` interfaces.

## Layout

```text
backend/        .NET solution (CrewVoice.slnx): src/Host, src/BuildingBlocks,
                src/Modules/<Module>/<Module>.<Layer>, tests/
frontend/       React + TypeScript + Vite SPA (src/employee, src/hr)
infrastructure/ Docker init scripts, IaC per environment
docs/specs/     one numbered spec per feature (source of truth for features)
docs/adr/       architecture decision records
docs/local/     architecture, review notes, MVP specification
```

## Non-negotiable rules (anonymity)

1. Employee identity (`oid`) lives only in the `users` schema and module.
2. No Contracts method takes or returns both an `oid` and response or
   message content.
3. No foreign keys and no `DbContext` mapping across schemas. One `DbContext`
   and one migration set per module.
4. A module references another module's `Contracts` project only.
5. The anonymous endpoint group rejects any `Authorization` header.
6. Never log, trace or store identifiers, answers or message text. Telemetry
   is scrubbed.
7. Never put real employee data in code, tests, fixtures, issues or commits.
   Test data is synthetic.

Details: `.claude/rules/anonymity.md` and `.claude/rules/backend-modules.md`.

## Commands

```bash
cp .env.example .env && docker compose up -d   # PostgreSQL 17 on 127.0.0.1:5432
dotnet build backend/CrewVoice.slnx
dotnet test backend/CrewVoice.slnx
docker compose down -v                         # wipe local data
```

Frontend commands: see `frontend/` once it is scaffolded.

## Database

One database (`crewvoice`), four schemas, four login roles
(`users_app`, `surveys_app`, `responses_app`, `conversations_app`), each
limited to its own schema. `crewvoice_admin` is for setup only and must never
appear in an app connection string. Never read or edit `.env`.

## Git workflow

- Branch: `<type>/<issue-number>-<short-slug>`, lowercase, max 50 chars.
- Commits: `<type>(<scope>): <subject>`, imperative, lowercase, max 72 chars.
  Scopes: users, surveys, responses, conversations, blocks, web-employee,
  web-admin, web, db, infra, ci.
- PR title is a Conventional Commit; description has `Closes #<n>` on its
  own line. Squash merge only. Add `privacy-review` for anonymity-sensitive
  changes.
- Do not commit, push or open a PR unless asked. Full rules:
  `docs/commit-and-branch-guidelines.md`.

## How we build a feature

spec (approved) → plan → scaffold → tests first → implement → verify.

- Specs live in `docs/specs/NNN-slug.md`. Do not build from a spec whose
  status is not `Approved`. See @docs/specs/README.md.
- Every acceptance criterion maps to a test.
- Every spec and PR must answer: what is the anonymity impact?

## Working style

- Prefer the smallest change that meets the spec. No speculative abstractions.
- Follow existing conventions in the module you touch.
- When unsure about a privacy question, stop and ask. Do not guess.
- Run build and tests before saying work is done.

## Where things are configured

- `.claude/rules/`: path-scoped rules, loaded when matching files are touched
- `.claude/commands/`: `/plan`, `/fix-issue`
- `.claude/skills/spec/`: interviews you and writes a spec
- `.claude/agents/`: `code-reviewer`, `test-writer`
- `.claude/hooks/`: blocks access to `.env` and other secrets
- `backend/CLAUDE.md`: backend-specific conventions
