# Crew Voice skills

Project skills for Claude Code. Each folder holds a `SKILL.md`, which Claude loads when the request matches its description, and a `references/` folder with the detail.

| Skill | Use for |
|---|---|
| `spec` | Interview and write a feature spec in `docs/specs/` |
| `crewvoice-dotnet-architecture` | Modules, layers, boundaries, schemas and roles, which skill to use. Holds `references/open-decisions.md`. |
| `crewvoice-dotnet-create-module` | Scaffold a module's five projects and wire it into the Host |
| `crewvoice-dotnet-cqrs` | Commands, queries, handlers, validators, `Result`/`Error`, behaviours |
| `crewvoice-dotnet-domain-ef` | Entities, EF configuration, DbContext, migrations, atomic writes |
| `crewvoice-dotnet-endpoints` | Minimal API endpoints, route groups, authorization policies, ProblemDetails |
| `crewvoice-dotnet-module-contracts` | In-process calls between modules through `Contracts` interfaces |
| `crewvoice-dotnet-implement-feature` | A spec, end to end, across layers and modules |
| `crewvoice-dotnet-anonymity` | Participation and owner keys, duplicates, unlinkability, thresholds, retention |
| `crewvoice-dotnet-cryptography` | Envelope encryption, HMAC, Key Vault, Managed Identity, key rotation |
| `crewvoice-dotnet-authentication` | Entra ID, app roles, policies, `ICurrentUser`, Microsoft Graph |
| `crewvoice-dotnet-background-jobs` | Hangfire, opening and closing rounds, reminders |
| `crewvoice-dotnet-audit-observability` | HR audit log, privacy-safe logging, OpenTelemetry, health checks |
| `crewvoice-dotnet-testing` | Unit, integration, API, architecture and privacy tests |

## Precedence

The `crewvoice-dotnet-*` skills follow the MVP architecture diagrams and the team rules as updated in PR #6 (Identity and Feedback modules, `audit` schema, Employee / HR / HR Admin roles, no anonymous endpoint group). PR #12 answered the four open decisions (.NET 11, Hangfire, the audit write, the Entra role values) and the migration approach; the skills are aligned to it. What is still open (who creates `audit.hr_action`, ...) is in `crewvoice-dotnet-architecture/references/open-decisions.md`. Ask before building in an open area.

Attribution and licence: see `ATTRIBUTION.md`.
