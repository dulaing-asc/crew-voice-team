# Crew Voice

Crew Voice is Ascentic's internal feedback and survey platform. Employees can send questions, ideas, suggestions, comments and concerns at any time, answer surveys, and see replies and status updates. HR collects feedback in one place, groups it into themes, runs surveys and tracks trends. Protecting employee identity is the central design constraint.

- **Delivery target:** MVP ready by 31 December 2026
- **Product owner:** Head of HR
- **Status:** early skeleton. The architecture is a draft under review, and the backend and frontend projects are scaffolds.

## Architecture at a glance

Crew Voice is a **modular monolith**: one React SPA and one .NET API, deployed as one Azure App Service app, backed by one PostgreSQL database with a schema per module. Modules call each other in-process, only through small `Contracts` interfaces.

| Module | Owns | Never holds |
|---|---|---|
| Users | Eligibility, HR directory, who responded to which survey | What anyone answered or said |
| Surveys | Survey definitions, question packs, schedules, status | Any `oid`, any response |
| Responses | Submitted answers (encrypted), batches, aggregates | Any `oid` |
| Conversations | Anonymous 1:1 threads with HR, HR inbox | Employee `oid` |

Anonymity is enforced structurally: employee identity lives only in the Users schema, no foreign keys cross schemas, content is envelope-encrypted with Azure Key Vault, and writes are batched and shuffled. See [docs/local/ARCHITECTURE.md](docs/local/ARCHITECTURE.md) for the full design.

> The architecture review ([meeting summary](docs/local/Crew%20voice%20architecture%20meeting%20summary.md)) lists four blockers to resolve before development starts. Where it differs from `ARCHITECTURE.md` (for example .NET 10 LTS instead of .NET 11, hosted services instead of Hangfire), the review is the more recent view.

## Tech stack

| Area | Choice |
|---|---|
| Backend | ASP.NET Core, Clean Architecture per module, REST (.NET 10 LTS recommended) |
| Data | PostgreSQL (Azure Flexible Server), EF Core, one `DbContext` and migration set per module |
| Frontend | React + TypeScript + Vite, single SPA with Employee and HR sections |
| Auth | Microsoft Entra ID (MSAL), app roles for HR |
| Secrets | Azure Key Vault + Managed Identity |
| Observability | Application Insights + OpenTelemetry, identifiers scrubbed |
| CI/CD and IaC | GitHub Actions, Bicep |
| Tests | xUnit, NetArchTest, Playwright |
| Tracking | GitHub Projects |

## Repository layout

```text
backend/
  CrewVoice.slnx
  src/
    Host/            one app: API endpoints, DI wiring, hosted jobs
    BuildingBlocks/  auth, anonymity guard, crypto, logging, jobs
    Modules/         Users, Surveys, Responses, Conversations
                     (each: Contracts, Api, Application, Domain, Infrastructure)
  tests/
frontend/            React + TypeScript SPA (src/employee, src/hr)
infrastructure/
  environments/      IaC per environment
docs/
  commit-and-branch-guidelines.md
  local/             architecture, review notes, MVP specification
docker-compose.yml
```

## Getting started

Prerequisites: .NET SDK, Node.js and npm, and Docker.

**Database**

```bash
cp .env.example .env     # then set local-only passwords
docker compose up -d     # PostgreSQL 17 on 127.0.0.1:5432
```

The first start creates the four module schemas (`users`, `surveys`, `responses`, `conversations`), each with its own login role (`users_app`, and so on) limited to that schema. Example connection string for the Users module:

```text
Host=localhost;Port=5432;Database=crewvoice;Username=users_app;Password=<USERS_DB_PASSWORD from .env>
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
- PRs that touch the anonymous endpoints, crypto, logging, or the Responses and Conversations modules need the `privacy-review` label

See [CONTRIBUTING.md](CONTRIBUTING.md) for the short version and [docs/commit-and-branch-guidelines.md](docs/commit-and-branch-guidelines.md) for the full rules. PR titles and descriptions are checked automatically.

## Documentation

| Document | Contents |
|---|---|
| [Commit and branch guidelines](docs/commit-and-branch-guidelines.md) | Issues, branching, commits, PRs, releases |
| [Architecture](docs/local/ARCHITECTURE.md) | Modules, data layer, encryption, anonymity design |
| [Architecture review summary](docs/local/Crew%20voice%20architecture%20meeting%20summary.md) | Blockers, gaps, recommended stack |
| [MVP specification v2.0](docs/local/Crew_Voice_MVP_Specification_v2.0.pdf) | Scope, roles, features |
| [Architecture diagram](docs/local/crew-voice-architecture.png) | Visual overview |
| [Architecture meeting transcript](docs/local/CrewVoice-Architecture-Meeting-Transcript.docx) | Source discussion |
