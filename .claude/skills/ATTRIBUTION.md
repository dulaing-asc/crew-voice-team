# Attribution

Seven `crewvoice-dotnet-*` skills are adapted from the Claude Code skills in:

- Repository: <https://github.com/ashankasr/modular-monolith-eventdriven>
- Commit: `07ae4c1c2a7b80333f24e9afd4db61043ca9d583` (6 May 2026)
- Author: Ashanka Randeniya

| Original skill | Crew Voice skill | Change |
|---|---|---|
| `dotnet-backend-modular-monolith-eventdriven-architecture` | `crewvoice-dotnet-architecture` | Modified |
| `dotnet-backend-modular-monolith-eventdriven-create-module` | `crewvoice-dotnet-create-module` | Modified |
| `dotnet-backend-modular-monolith-eventdriven-cqrs-patterns` | `crewvoice-dotnet-cqrs` | Modified |
| `dotnet-backend-modular-monolith-eventdriven-implement-feature` | `crewvoice-dotnet-implement-feature` | Modified |
| `dotnet-backend-modular-monolith-domain-ef` | `crewvoice-dotnet-domain-ef` | Modified |
| `dotnet-backend-modular-monolith-presentation-endpoints` | `crewvoice-dotnet-endpoints` | Modified |
| `dotnet-backend-modular-monolith-eventdriven-integration-events-consumers` | `crewvoice-dotnet-module-contracts` | Replaced (events and consumers → in-process Contracts calls) |
| `dotnet-backend-modular-monolith-eventdriven-saga` | none | Removed (Crew Voice uses no message broker or sagas) |

These six skills are new and written for Crew Voice: `crewvoice-dotnet-anonymity`, `crewvoice-dotnet-cryptography`, `crewvoice-dotnet-authentication`, `crewvoice-dotnet-background-jobs`, `crewvoice-dotnet-audit-observability` and `crewvoice-dotnet-testing`.

## Licence

At that commit the source repository has **no LICENSE file**, and GitHub reports no licence for it. Without a licence, the default is "all rights reserved". Before you publish these skills beyond the Crew Voice team, or rely on them long term, confirm with the author that adapting them is allowed. Keep this file and the "Adapted from" lines in the SKILL.md files.
