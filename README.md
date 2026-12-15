# Crew Voice

Crew Voice is Ascentic's internal feedback and survey platform. Employees can send questions, ideas, suggestions, comments and concerns at any time, answer surveys, and see replies and status updates. HR collects feedback in one place, groups it into themes, runs surveys and tracks trends. Protecting employee identity is the central design constraint.

- **Delivery target:** MVP ready by 31 December 2026
- **Product owner:** Head of HR
- **Status:** early skeleton. The architecture is an interim draft ([docs/architecture.md](docs/architecture.md)) until the Technical Design Document is approved, and the backend and frontend projects are scaffolds.

## Architecture at a glance

Crew Voice is a **modular monolith**: one ASP.NET Core app on one Azure App Service, serving two React portals (Employee and HR) from one React project, backed by one PostgreSQL database with one schema and one login per module. Modules call each other in-process, only through small `Contracts` interfaces.

| Module | Owns | Never holds |
|---|---|---|
| Identity | Validates the Entra token, roles, one-way keys, employee list and count. Stateless | Any stored data |
| Surveys | Surveys, versions, questions, rounds (schedule, state, eligible count) | Any employee ID, any answer |
| Responses | Participation (until the round closes), encrypted answers, round results | Any employee ID; no key or time on an answer |
| Feedback | Feedback items, one reply per item, HR inbox, owner index for My voice | An author |
| Audit | Append-only HR activity log (`audit` schema) | Any employee data |

Anonymity is enforced structurally: no employee ID is stored anywhere (employees are recognised only through one-way keys), no foreign keys cross schemas, content is envelope-encrypted with Azure Key Vault, answers carry no key and no timestamp, participation is deleted when a round closes, and results appear only for 7 or more answers. See [docs/architecture.md](docs/architecture.md) for the full design.

> `docs/architecture.md` is an interim draft. The four earlier open decisions are answered (.NET 11, Hangfire, audit rows written in the module's own transaction, and the Entra roles `Employee`, `CrewVoice.HR` and `CrewVoice.HRAdmin`). One point is still open and needs tech lead approval: who creates the audit table. See section 11 of that document.

## Tech stack

| Area | Choice |
|---|---|
| Backend | ASP.NET Core on .NET 11, Clean Architecture per module, REST |
| Data | PostgreSQL (Azure Flexible Server), EF Core, one `DbContext` and migration set per module. Migrations run in the deploy pipeline, not at app startup |
| Background jobs | Hangfire (Hangfire.PostgreSql), in its own `hangfire` schema |
| Frontend | React + TypeScript + Vite, one project with Employee and HR portals |
| Auth | Microsoft Entra ID (MSAL), app roles Employee, HR and HR Admin |
| Secrets | Azure Key Vault + Managed Identity |
| Observability | Application Insights + OpenTelemetry, identifiers scrubbed |
| CI/CD and IaC | GitHub Actions, Terraform |
| Tests | xUnit, NetArchTest, Playwright |
| Tracking | GitHub Projects |

## Repository layout

```text
backend/
  CrewVoice.slnx
  src/
    Host/            one app: API endpoints, DI wiring, hosted jobs
    BuildingBlocks/  auth, crypto, audit, logging, jobs
    Modules/         Identity, Surveys, Responses, Feedback
                     (each: Contracts, Api, Application, Domain, Infrastructure)
  tests/
frontend/            React + TypeScript SPA (src/employee, src/hr)
infrastructure/
  environments/      IaC per environment
docs/
  architecture.md    interim architecture draft (until the TDD is approved)
  commit-and-branch-guidelines.md
docker-compose.yml
```

## Getting started

Prerequisites: .NET SDK, Node.js and npm, and Docker.

**Database**

```bash
cp .env.example .env     # then set local-only passwords
docker compose up -d     # PostgreSQL 17 on 127.0.0.1:5432
```

The first start creates five schemas (`surveys`, `responses`, `feedback`, `audit` and `hangfire`). Each has two logins, limited to that schema: `<schema>_owner` (runs migrations, a deploy step) and `<schema>_app` (the running app, data access only). Identity is stateless and has none. The `*_app` logins of Surveys, Responses and Feedback can only INSERT into `audit.hr_action`; `audit_app` can only read it. If you started the database before this change, run `docker compose down -v` once to recreate it, and add the new password variables from `.env.example` to your `.env`. Example connection string for the Surveys module (the app uses the `_app` login; the `_owner` login is for migrations only):

```text
Host=localhost;Port=5432;Database=crewvoice;Username=surveys_app;Password=<SURVEYS_APP_DB_PASSWORD from .env>
```

Run `docker compose down -v` to wipe the data and start fresh.

**Backend**

```bash
dotnet build backend/CrewVoice.slnx
dotnet run --project backend/src/Host
```

**Frontend**

```bash
cd frontend
npm install
npm run dev      # start the Vite dev server
npm run build    # type-check and build
npm run lint
```

## Ground rules

- **Never commit secrets**, connection strings, `.env` files, or real employee data (names, emails, survey answers, thread text). Test data is synthetic.
- **No method on a `Contracts` interface may take or return both an identity (`oid`) and response or message content.**
- Modules reference each other's `Contracts` project only, and no `DbContext` maps another module's schema.
- Results are shown only for groups of at least 7 responses.

## Contributing

Work follows trunk-based development: short-lived branches, reviewed pull requests, squash merges into `main`, all linked to an approved GitHub Projects user story.

- Branches: `<type>/<issue-number>-<short-slug>`, for example `feat/42-survey-builder-publish`
- Commits and PR titles: Conventional Commits with the module as scope, for example `feat(surveys): version published question packs`
- PRs that touch keys or crypto, logging or telemetry, a `Contracts` project, audit logging, job arguments, or the Responses and Feedback modules need the `privacy-review` label

See [CONTRIBUTING.md](CONTRIBUTING.md) for the short version and [docs/commit-and-branch-guidelines.md](docs/commit-and-branch-guidelines.md) for the full rules. PR titles and descriptions are checked automatically.

## Documentation

| Document | Contents |
|---|---|
| [Commit and branch guidelines](docs/commit-and-branch-guidelines.md) | Issues, branching, commits, PRs, releases |
| [Architecture (interim draft)](docs/architecture.md) | Modules, data layer, keys and encryption, anonymity design, open decisions. Superseded by the TDD once approved |
