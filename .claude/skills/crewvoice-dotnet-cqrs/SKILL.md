---
name: crewvoice-dotnet-cqrs
description: Use this skill when the user asks to "create a command", "create a query", "create a handler", "add a use case", "add validation", "add a validator", "add repository methods", "return a Result", "add an error", "call another module from a handler", "add a pipeline behavior", or asks how CQRS, MediatR, Result/Error, unit of work or FluentValidation work in the Crew Voice backend.
---

# CQRS Patterns: Commands, Queries, Handlers

This skill guides any Application-layer slice in the Crew Voice .NET 11 modular monolith.

Load `references/cqrs-patterns.md` for:

1. **CQRS type hierarchy**: `ICommand`, `ICommand<T>`, `IQuery<T>` and handlers (MediatR, version per D-16)
2. **Result/Error pattern**: `Result<T>`, `Error`, `ErrorType`, implicit conversion, safe messages
3. **Entity base types**: `Entity<TKey>`, opt-in `IAuditable`, `IAnonymousEntity` (no inherited timestamps or identity fields)
4. **Repository + unit of work**: module-specific UoW, one `SaveChangesAsync` per command
5. **Cross-module calls**: calling another module's Contracts from a handler (`async`/`await`)
6. **FluentValidation**: auto-wired via `ValidationBehavior`
7. **Privacy-safe pipeline behaviours**: logging without payloads
8. **Mapping**: manual projection by default; Mapster only for HR-side configuration DTOs
9. **Folder conventions**: feature-slice folders

## How to use

1. Read the requirement; decide Command (write) or Query (read).
2. Load `references/cqrs-patterns.md`.
3. Decide which module owns it (see `crewvoice-dotnet-architecture`). If it needs another module, use that module's Contracts (`crewvoice-dotnet-module-contracts`).
4. If the data is about employees (answers, feedback, participation), apply `crewvoice-dotnet-anonymity` before writing the handler.
5. Generate files following the reference patterns.

Canonical examples: **Surveys** for plain HR-managed CRUD, **Responses** (`SubmitResponse`) for an anonymous, cross-module, atomic command.

## Non-negotiables

- Handlers never log, return or put in an `Error` message: answers, feedback text, participation/ownership keys, or Entra `oid`s.
- A command writes through its own module's `I<Module>UnitOfWork` once, so the whole change is one transaction.
- No `IPublishEndpoint`, `IBus`, `IEventBus`, outbox or integration events: cross-module work is a direct Contracts call.

---
Adapted from the `dotnet-backend-modular-monolith-eventdriven-cqrs-patterns` skill in [ashankasr/modular-monolith-eventdriven](https://github.com/ashankasr/modular-monolith-eventdriven) (commit `07ae4c1`). See `.claude/skills/ATTRIBUTION.md`.
