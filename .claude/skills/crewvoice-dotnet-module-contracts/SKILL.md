---
name: crewvoice-dotnet-module-contracts
description: Use this skill when the user asks "how do modules communicate", "call another module", "add a Contracts interface", "expose X to another module", "add a cross-module call", "implement ISurveyCatalog", "get the participation key", "get the owner key", "check the current user's role", "add a contract method", or asks how in-process module-to-module calls, Contracts projects and their privacy rules work in the Crew Voice backend. Replaces integration events and message consumers, which this project does not use.
---

# Module Contracts: In-Process Cross-Module Calls

Modules talk to each other **only** through interfaces in the callee's `<Module>.Contracts` project, implemented inside the callee and resolved from DI in the same process. There is no broker, no integration event, no consumer, no outbox and no saga.

Load `references/contracts-patterns.md` for:

1. **Contract anatomy**: interfaces + DTO records, where they live, what they may contain
2. **The privacy rule**: never identity + content in one method; never a raw `oid`
3. **Implementation and registration** in the owning module
4. **Calling a contract** from a handler or job (`async`/`await`, `CancellationToken`)
5. **Catalogue**: every Crew Voice contract and why it exists
6. **Transactions across modules**: what is and isn't atomic, idempotent steps
7. **Project references** and architecture tests
8. **Decision guide**: contract call vs Hangfire job vs keeping it inside the module

## How to use

1. Confirm the caller really needs the other module (prefer keeping logic in the owning module).
2. Load `references/contracts-patterns.md`.
3. Add or extend the interface in the **callee's** `Contracts` project; DTOs as `sealed record`s.
4. Check the privacy rule (§2) and get it reviewed (`privacy-review` label).
5. Implement it in the callee (`Application/Contracts/` or `Infrastructure/` for external adapters) and register it in `Add<Module>Module`.
6. Reference the callee's `Contracts` project from the caller's `Application` (or `Infrastructure`).
7. Update the architecture/reflection tests (`crewvoice-dotnet-testing`).

## Conflict note

Contract names follow PR #6 (`ISurveyCatalog.GetOpenRoundAsync`, `IParticipationKeys`, `IOwnerKeys`, `IEmployeeDirectory.CountAsync`, `ICurrentUser.HrActor`, `IAuditLog.Record`). The key calls carry an `Async` suffix here (D-9). The old draft names (`IParticipation.TryRecordAsync`, `IHrDirectory`) are gone; don't implement them.

---
Adapted from the `dotnet-backend-modular-monolith-eventdriven-integration-events-consumers` skill in [ashankasr/modular-monolith-eventdriven](https://github.com/ashankasr/modular-monolith-eventdriven) (commit `07ae4c1`). The broker-based consumer, saga and outbox material was removed. See `.claude/skills/ATTRIBUTION.md`.
