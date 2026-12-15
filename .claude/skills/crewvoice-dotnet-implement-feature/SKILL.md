---
name: crewvoice-dotnet-implement-feature
description: Use this skill when the user asks to "implement a feature end-to-end", "build a full pipeline", "add a new endpoint with everything wired up", "implement X from API to domain", "scaffold the full stack for X", "implement this spec", or when a request touches several layers or modules of the Crew Voice backend (Api → Application → Domain → Infrastructure, Contracts, jobs). Orchestrates the other crewvoice-dotnet-* skills in the right order.
---

# Full-Pipeline Feature Implementation

End-to-end delivery in the Crew Voice .NET 11 modular monolith, from an approved spec through every layer to a tested HTTP endpoint or job.

Load `references/feature-pipeline.md` for:

1. **Phase 0: Spec gate**: only build from an `Approved` spec in `docs/specs/` (`CLAUDE.md`)
2. **Phase 1: Brainstorm**: operation, domain impact, **anonymity impact**, cross-module story, HTTP contract, validation
3. **Phase 2: Pipeline design**: decision matrix for layers, contracts, jobs, crypto, audit
4. **Phase 3: Implementation order**: tests first, then inner layers outwards
5. **Phase 4: Layer-by-layer**: pointers into the specialist skills
6. **Phase 5: Verification**: build, tests, privacy checklist

## How to use

1. Check the spec is `Approved`. If not, stop and suggest the `spec` skill.
2. Load `references/feature-pipeline.md`.
3. Work through Phase 1 and **share the answers with the user before writing code**, especially the anonymity impact. If any answer depends on an open decision or conflict (`crewvoice-dotnet-architecture/references/open-decisions.md`), say so and ask.
4. Fill the Phase 2 matrix.
5. Write tests for each acceptance criterion first (`[Trait("AC", "NNN-ACn")]`), then implement in Phase 3 order, loading specialist skills as needed.
6. Complete the Phase 5 checklist; run `dotnet build backend/CrewVoice.slnx` and `dotnet test backend/CrewVoice.slnx`.

**Critical rules:** never skip the brainstorm; when a privacy question is unclear, stop and ask; prefer the smallest change that meets the spec.

---
Adapted from the `dotnet-backend-modular-monolith-eventdriven-implement-feature` skill in [ashankasr/modular-monolith-eventdriven](https://github.com/ashankasr/modular-monolith-eventdriven) (commit `07ae4c1`). See `.claude/skills/ATTRIBUTION.md`.
