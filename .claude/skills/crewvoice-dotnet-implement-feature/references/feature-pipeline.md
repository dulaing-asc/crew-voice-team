# Full-Pipeline Feature Implementation: Complete Reference

Work through the phases in order. Each phase produces artefacts that gate the next.

---

## Phase 0: Spec gate

- The feature has a spec in `docs/specs/NNN-slug.md` with `status: Approved` (approved in ISO review). Otherwise stop: use the `spec` skill to draft one, then `/plan`.
- Read its acceptance criteria and its **Anonymity impact** section.
- Note the issue number (`Closes #n`) and requirement IDs (CV-xx / PR-xx).

---

## Phase 1: Brainstorm

Answer every question and confirm with the user before writing code.

### 1.1 The operation

| Question | Why it matters |
|---|---|
| What action does the user/system take? | Command/query name, domain method, HTTP verb |
| Who triggers it: employee, HR, or a scheduled job? | Route group + policy, or Hangfire |
| Which module owns the data? | Where every file goes |
| Write or read? | Command vs query, UoW |
| Input / output? | Request record, response DTO, status code |

### 1.2 Domain impact

| Question | Why it matters |
|---|---|
| Does it change state? | `SaveChangesAsync` in one transaction |
| New entity or new property? | `crewvoice-dotnet-domain-ef` first |
| Invariants and failure cases? | `Result` errors with fixed messages |
| HR action? | `IAuditLog.Record(...)` in the same transaction |

### 1.3 Anonymity impact (mandatory)

| Question | If yes |
|---|---|
| Does it touch what an employee answered, wrote or did? | Anonymous entity; `crewvoice-dotnet-anonymity` |
| Does it need to know *who* is calling beyond the role? | Only via Identity contracts (part key / owner key), never a stored `oid` |
| Does it store any time or order information about employee data? | Dates only; no per-row timestamps; no insertion-order reads |
| Does it show results or aggregates? | Minimum group size from configuration; no partial numbers; no combinable filters |
| Does it read another employee's data? | Owner-index check; 404 when not owned |
| Does it write logs, telemetry, job arguments, error messages or exports? | Nothing from the forbidden list (`crewvoice-dotnet-audit-observability`) |
| Does it change a `*.Contracts` project, crypto, logging or job arguments? | `privacy-review` label |
| Does it depend on an open decision or conflict (D-*/C-*)? | Ask first |

### 1.4 Cross-module story

| Question | Answer options |
|---|---|
| Does it need data or a decision from another module? | Yes → call that module's Contracts (`crewvoice-dotnet-module-contracts`) |
| Must something happen later or on a schedule? | Yes → Hangfire job (`crewvoice-dotnet-background-jobs`) |
| Would two modules need to write atomically? | Redesign: the data belongs in one module |

There is no "publish an event" option: no broker, consumers, outbox or saga.

### 1.5 HTTP contract

```
Verb:     GET / POST / PUT / DELETE
Route:    /api/<resource>[/{id}]       (HR prefix pending D-8)
Policy:   Policies.Employee | Policies.Hr
Request:  { ... } | path params | query string
Response: 200 { ... } | 201 { id } | 204
Errors:   400 | 401 | 403 | 404 | 409   (ProblemDetails with code, no request values)
```

### 1.6 Validation rules

Required fields, lengths, ranges, business rules → FluentValidation (shape) or domain `Result` (business rules).

---

## Phase 2: Pipeline design

| Needed? | Condition | Artefacts |
|---|---|---|
| **Domain entity / value object** | New concept | Entity, EF configuration, migration |
| **Repository/store method** | New query or atomic write | Interface in Domain + Infrastructure implementation |
| **Command + handler** | Write | `XxxCommand.cs`, `XxxCommandHandler.cs` |
| **Query + handler** | Read | `XxxQuery.cs` (+ DTO), `XxxQueryHandler.cs` |
| **Validator** | User input | `XxxCommandValidator.cs` |
| **Contract method (callee)** | Another module must call this one | Interface + DTO in `<Callee>.Contracts`, implementation, DI |
| **Contract call (caller)** | This module needs another | `ProjectReference` to `<Callee>.Contracts`, injected interface |
| **Encryption** | Stores employee text/answers | `IEnvelopeCipher` (`crewvoice-dotnet-cryptography`) |
| **HMAC key** | Needs "same person" without identity | Identity's `IParticipationKeyProvider` / `IOwnerKeyProvider` |
| **Audit** | HR action | `IAuditLog.Record` |
| **Hangfire job** | Scheduled or deferred work | Job class, registration, idempotency |
| **Endpoint** | Callable over HTTP | `MapXxx` in `<Module>Endpoints.cs` |
| **Tests** | Always | Unit, integration, API, architecture/privacy as applicable |

---

## Phase 3: Implementation order

```
0. Tests for each acceptance criterion (failing), tagged [Trait("AC", "NNN-ACn")]
1. Domain
   a. Entity behaviour / factory (Result-returning)
   b. Errors
   c. Repository/store interface
2. Contracts (if another module needs this one)
   a. Interface + DTO in the callee's Contracts
3. Application
   a. Command/query + DTOs
   b. Handler (calls Contracts, crypto, audit)
   c. Validator
   d. Contract implementation (callee side)
4. Infrastructure
   a. EF configuration, DbSet
   b. Repository/store implementation (transactions, advisory locks)
   c. Migration (review SQL)
   d. DI registration in Add<Module>Module
   e. Jobs (if any) + registration
5. Api
   a. Request record, endpoint, policy
   b. MapEndpoints() if new module
6. Make the tests pass; add negative/privacy tests
```

Domain is pure C#; Application depends on Domain and Contracts; Infrastructure implements Application/Domain interfaces; Api maps HTTP to Application last.

---

## Phase 4: Layer by layer

### 4.1 Domain
```csharp
public Result AddReply(Guid replyId, byte[] encryptedText, DateOnly today)
{
    if (_reply is not null) return Result.Failure(ItemErrors.AlreadyReplied);   // one reply per item (+ unique index)
    if (Type != ItemType.Question) return Result.Failure(ItemErrors.RepliesOnlyToQuestions);
    _reply = Reply.Create(replyId, Id, encryptedText, today);
    return Result.Success();
}
```
> `crewvoice-dotnet-domain-ef`

### 4.2 Application
```csharp
public sealed class ReplyToItemCommandHandler(
    IItemRepository items, IEnvelopeCipher cipher, IIdGenerator ids, IClock clock,
    IAuditLog auditLog, IConversationsUnitOfWork unitOfWork) : ICommandHandler<ReplyToItemCommand>
{
    public async Task<Result> Handle(ReplyToItemCommand command, CancellationToken ct)
    {
        var item = await items.GetByIdAsync(command.ItemId, ct);
        if (item is null) return Result.Failure(ItemErrors.NotFound(command.ItemId));

        var encrypted = await cipher.EncryptAsync(Encoding.UTF8.GetBytes(command.Text), EnvelopePurpose.FeedbackReply,
            associatedData: item.Id, ct);
        var result = item.AddReply(ids.NewId(), encrypted, clock.Today);
        if (result.IsFailure) return result;

        auditLog.Record(AuditAction.ItemReplied, $"item:{item.Id}");
        await unitOfWork.SaveChangesAsync(ct);
        return Result.Success();
    }
}
```
> `crewvoice-dotnet-cqrs`, `crewvoice-dotnet-cryptography`, `crewvoice-dotnet-audit-observability`

### 4.3 Contracts (when crossing modules)
> `crewvoice-dotnet-module-contracts`

### 4.4 Infrastructure: persistence
```bash
dotnet ef migrations add AddReply \
  --project backend/src/Modules/Conversations/Conversations.Infrastructure \
  --startup-project backend/src/Modules/Conversations/Conversations.Infrastructure \
  --context ConversationsDbContext --output-dir Persistence/Migrations
```
> `crewvoice-dotnet-domain-ef`

### 4.5 Infrastructure: jobs (if applicable)
> `crewvoice-dotnet-background-jobs`

### 4.6 Api
```csharp
hr.MapPost("/{itemId:guid}/reply", async Task<Results<NoContent, ProblemHttpResult>> (
    Guid itemId, ReplyRequest request, ISender sender, CancellationToken ct) =>
{
    var result = await sender.Send(new ReplyToItemCommand(itemId, request.Text), ct);
    return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
})
.WithSummary("Reply to a question (one reply per item)");
```
> `crewvoice-dotnet-endpoints`

### 4.7 Tests
> `crewvoice-dotnet-testing`

---

## Phase 5: Verification checklist

### Build and structure
- [ ] `dotnet build backend/CrewVoice.slnx`: 0 errors, no new warnings
- [ ] Files in the right layer and module; only `Contracts` referenced across modules
- [ ] Architecture tests pass

### Domain and Application
- [ ] Factories/behaviours return `Result`; errors have fixed messages
- [ ] One `SaveChangesAsync` per command; HR actions audited in it
- [ ] Validators for user input; no attempted values echoed
- [ ] `async`/`await` + `CancellationToken` all the way

### Persistence
- [ ] `IEntityTypeConfiguration<T>` per entity; `DbSet` for roots only
- [ ] Migration reviewed: no timestamps/identity/serial columns or cross-schema FKs on anonymous tables
- [ ] No merged migration edited

### Anonymity and privacy
- [ ] No employee `oid`/email/name stored, logged, returned or put in a URL
- [ ] Keys and ciphertext never in responses, logs, errors, job arguments or telemetry
- [ ] Anonymous rows: UUIDv4 ids, `DateOnly` dates, no ordering by insertion
- [ ] Results/exports respect the configured minimum group size
- [ ] Employee-owned resources return 404 to other employees
- [ ] `privacy-review` label if Contracts, crypto, logging, job arguments, Responses or Conversations changed

### Api
- [ ] Explicit policy on the group; `TypedResults`; `ToProblem()` for failures
- [ ] `.WithSummary(...)`; module mapped in `MapEndpoints()`

### Tests
- [ ] Every acceptance criterion has a test tagged with its AC id
- [ ] Negative tests: 401, 403, 404-not-yours, 409 duplicates, validation 400
- [ ] Privacy tests for the touched area (logs, responses, schema)
- [ ] `dotnet test backend/CrewVoice.slnx` passes

### Runtime smoke test (local)
- [ ] `docker compose up -d`; app starts; migrations applied in Development
- [ ] Happy path and one failure path via `backend/src/Host/Host.http` with a dev token
- [ ] Hangfire job (if any) runs once and is idempotent on re-run

---

## Quick reference: which skill next

| Task | Skill |
|---|---|
| Entity, EF configuration, migration, transaction | `crewvoice-dotnet-domain-ef` |
| Command/query/handler/validator | `crewvoice-dotnet-cqrs` |
| Cross-module call | `crewvoice-dotnet-module-contracts` |
| Endpoint | `crewvoice-dotnet-endpoints` |
| New module | `crewvoice-dotnet-create-module` |
| Keys, retention, thresholds | `crewvoice-dotnet-anonymity` |
| Encryption, HMAC, Key Vault | `crewvoice-dotnet-cryptography` |
| Entra, roles, Graph | `crewvoice-dotnet-authentication` |
| Scheduled work | `crewvoice-dotnet-background-jobs` |
| Audit log, telemetry, logging | `crewvoice-dotnet-audit-observability` |
| Tests | `crewvoice-dotnet-testing` |
| Architecture or open decisions | `crewvoice-dotnet-architecture` |
