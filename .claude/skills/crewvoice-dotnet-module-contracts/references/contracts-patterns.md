# Module Contracts: Complete Reference

---

## 1. Contract anatomy

### Where they live

```
backend/src/Modules/<Module>/<Module>.Contracts/
  I<Capability>.cs          ← interface other modules call
  <Dto>.cs                  ← immutable records used by those interfaces (or co-located)
  AssemblyReference.cs
```

`Contracts` has **no project references** (rule in `backend-modules.md`): no Domain, no BuildingBlocks, no EF, no ASP.NET.

### Shape

```csharp
namespace Surveys.Contracts;

public interface ISurveyCatalog
{
    /// Returns the round only if it is Open, with the questions of its version; otherwise null.
    Task<OpenRoundDto?> GetOpenRoundAsync(Guid roundId, CancellationToken cancellationToken = default);
}

public sealed record OpenRoundDto(Guid RoundId, Guid SurveyId, Guid VersionId, IReadOnlyList<QuestionDto> Questions);
public sealed record QuestionDto(Guid QuestionId, string QuestionKey, string Type, bool Required, int? RatingScale,
    IReadOnlyList<Guid> OptionIds);
```

**Rules:**
- Interfaces + `sealed record` DTOs only; primitives, `Guid`, `DateOnly`, enums declared in Contracts, nested records.
- Async (`Task`/`ValueTask`) for anything that touches a database, Key Vault or Graph; always accept a `CancellationToken`.
- Return `null`/`bool`/small DTOs. Contracts don't reference BuildingBlocks, so they don't return `Result<T>`; the caller maps `null` to its own error.
- No domain entities, no `IQueryable`, no `DbContext`, no `HttpContext`.
- Design for the caller's need, not for "expose everything".

---

## 2. The privacy rule

> **No Contracts method takes or returns both an employee identity and content.**
> **No Contracts method returns a raw Entra `oid` (or UPN, email, name) of an employee.**

| Term | Includes |
|---|---|
| Employee identity | `oid`, UPN, email, display name, Graph user id, anything that resolves to a person |
| Content | Answers, feedback text, replies, encrypted payloads, per-person results |
| Pseudonymous keys | `ParticipationKey`, `OwnerKey`: allowed to cross from Identity to the module that stores them, never to the client, never alongside identity |
| HR actor | HR person's `oid` + name for the audit log: allowed (HR actions are accountable), only via `ICurrentUser.GetHrActor()` |

Allowed: `IParticipationKeyProvider.GetPartKeyAsync(roundId)`: Identity reads the caller internally and returns a pseudonymous key; no identity leaves Identity.
Forbidden: `IDirectory.GetOidAsync()`, `IResponses.GetAnswersFor(oid)`, `IIdentity.ComputeKey(oid, roundId)` (takes identity from outside Identity).

Enforcement: a reflection test over every `*.Contracts` assembly (`crewvoice-dotnet-testing` §5), NetArchTest dependency rules, and the `privacy-review` label on every PR touching a `*.Contracts` project.

---

## 3. Implementation and registration

The owning module implements its contracts. Implementations are ordinary classes resolved from DI.

```csharp
// Surveys.Application/Contracts/SurveyCatalog.cs
public sealed class SurveyCatalog(IRoundRepository rounds, ISurveyVersionRepository versions) : ISurveyCatalog
{
    public async Task<OpenRoundDto?> GetOpenRoundAsync(Guid roundId, CancellationToken cancellationToken = default)
    {
        var round = await rounds.GetByIdAsync(roundId, cancellationToken);
        if (round is null || round.State != RoundState.Open)
            return null;

        var version = await versions.GetWithQuestionsAsync(round.VersionId, cancellationToken);
        return new OpenRoundDto(round.Id, round.SurveyId, round.VersionId,
            version!.Questions.Select(q => q.ToDto()).ToList());
    }
}

// Surveys.Infrastructure/Extensions/SurveysModule.cs
services.AddScoped<ISurveyCatalog, SurveyCatalog>();
```

External adapters (Graph, Key Vault) implement contracts in the owning module's Infrastructure:

```csharp
// Identity.Infrastructure/Directory/GraphEmployeeDirectory.cs   (see crewvoice-dotnet-authentication)
internal sealed class GraphEmployeeDirectory(GraphServiceClient graph, IOptions<EntraOptions> options) : IEmployeeDirectory { ... }
```

Scoped lifetime by default (they depend on scoped DbContexts / the current request).

---

## 4. Calling a contract

```csharp
public sealed class OpenRoundCommandHandler(
    IRoundRepository rounds,
    IEmployeeDirectory employees,                  // Identity.Contracts
    ISurveysUnitOfWork unitOfWork) : ICommandHandler<OpenRoundCommand>
{
    public async Task<Result> Handle(OpenRoundCommand command, CancellationToken cancellationToken)
    {
        var round = await rounds.GetByIdAsync(command.RoundId, cancellationToken);
        if (round is null) return Result.Failure(RoundErrors.NotFound(command.RoundId));

        var eligible = await employees.CountAsync(cancellationToken);   // in-process, awaited
        var result = round.Open(eligible);
        if (result.IsFailure) return result;

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
```

- Inject the interface; never the implementation type.
- `await` with the handler's `CancellationToken`.
- A contract call is a plain method call: exceptions propagate. Expected "not found/not open" comes back as `null`/`false`.
- Don't call contracts from Domain; Domain stays pure.

---

## 5. Catalogue (working names, D-9)

### Identity.Contracts (stateless)

```csharp
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    bool IsInRole(string role);                    // claim check, no I/O
    HrActor GetHrActor();                          // throws if the caller is not HR
}
public sealed record HrActor(Guid HrOid, string DisplayName);   // HR only: for the audit log

public interface IParticipationKeyProvider
{
    Task<ParticipationKey> GetPartKeyAsync(Guid roundId, CancellationToken ct = default);   // HMAC(K_part, round ‖ oid)
}

public interface IOwnerKeyProvider
{
    Task<OwnerKey> GetOwnerKeyAsync(CancellationToken ct = default);                        // HMAC(K_owner, oid)
    Task<IReadOnlyList<OwnerKey>> GetOwnerKeyCandidatesAsync(CancellationToken ct = default); // current + previous key versions (rotation)
}

public interface IEmployeeDirectory
{
    Task<int> CountAsync(CancellationToken ct = default);   // eligible employees (D-18)
}

// Pending D-4 (Teams): keeps every oid inside Identity
public interface IRoundReminderService
{
    Task<int> SendRemindersAsync(Guid roundId, Func<ParticipationKey, CancellationToken, Task<bool>> hasAnswered,
        CancellationToken ct = default);   // returns only a count
}
```

`ParticipationKey` / `OwnerKey` live in `Identity.Contracts.Keys`: sealed classes wrapping `byte[] Value` + `int KeyVersion`, `ToString()` returns `"[redacted]"`, and a JSON converter that throws on serialisation (`crewvoice-dotnet-cryptography` §4).

### Surveys.Contracts

```csharp
public interface ISurveyCatalog
{
    Task<OpenRoundDto?> GetOpenRoundAsync(Guid roundId, CancellationToken ct = default);
}

public interface IRoundLifecycle          // used by the close-round job
{
    Task<IReadOnlyList<Guid>> GetRoundsDueForClosingAsync(DateOnly today, CancellationToken ct = default);
    Task BeginClosingAsync(Guid roundId, CancellationToken ct = default);   // Open → Closing, idempotent
    Task MarkClosedAsync(Guid roundId, CancellationToken ct = default);     // Closing → Closed, idempotent
}
```

### Responses.Contracts

```csharp
public interface IRoundCloser
{
    Task<RoundCloseOutcome> CloseRoundAsync(Guid roundId, CancellationToken ct = default);   // idempotent
}
public sealed record RoundCloseOutcome(Guid RoundId, bool ResultsReleased);   // no count below the threshold

public interface IParticipationLookup     // reminder job only (D-4)
{
    Task<bool> HasAnsweredAsync(Guid roundId, ParticipationKey key, CancellationToken ct = default);
}
```

`HasAnsweredAsync` takes a pseudonymous key, not an identity, and returns a boolean, not content.

### Conversations.Contracts

None needed for the MVP. Don't create speculative ones.

### BuildingBlocks (not a module)

`IAuditLog.Record(AuditAction action, string target)`: every module, every HR action (`crewvoice-dotnet-audit-observability`).

---

## 6. Transactions across modules

A contract call runs on the callee's own `DbContext` and connection. **It is not part of the caller's transaction.**

| Flow | How consistency is kept |
|---|---|
| Submit (Responses) | Reads Surveys (round open) but writes only Responses tables, in one Responses transaction, under an advisory lock that the close job also takes. |
| Open round (Surveys) | Calls Identity (Graph count, no DB), writes Surveys only. |
| Close round (job) | Three steps in three modules' transactions, each **idempotent**: `BeginClosingAsync` → `CloseRoundAsync` → `MarkClosedAsync`. Hangfire retries the whole job; finished steps are no-ops. |

Rules:
- Never pass a `DbContext`, `DbTransaction` or `DbConnection` through a contract.
- Order cross-module steps so a crash between them leaves a state the next retry can finish.
- If two modules would need one atomic write, the data is in the wrong module.

---

## 7. Project references and tests

```xml
<!-- Responses.Application.csproj -->
<ProjectReference Include="..\..\Surveys\Surveys.Contracts\Surveys.Contracts.csproj" />
<ProjectReference Include="..\..\Identity\Identity.Contracts\Identity.Contracts.csproj" />
```

| Reference | Allowed |
|---|---|
| `<A>.Application` / `<A>.Infrastructure` → `<B>.Contracts` | ✅ |
| `<A>.*` → `<B>.Application/Domain/Infrastructure/Api` | ❌ |
| `<B>.Contracts` → anything | ❌ |
| `Host/Jobs` → `<B>.Contracts` | ✅ (cross-module jobs) |

Tests to add or update (`crewvoice-dotnet-testing`): NetArchTest dependency rules, the Contracts privacy reflection test, and an integration test for each new contract's happy path and "not found/not open" path.

---

## 8. Decision guide

| Need | Use |
|---|---|
| Another module's data/decision during a request | Contract call (async) |
| Something that must happen at a time (open/close a round, reminders) | Hangfire job calling contracts (`crewvoice-dotnet-background-jobs`) |
| A reaction inside the same module | Call it in the handler, same unit of work |
| Two modules need to write atomically | Redesign: move the data into one module |
| "Notify other modules that X happened" with no caller waiting | Not needed in the MVP. If it ever is, an in-process notification with no content, after commit |

---

## 9. Checklist: adding a contract method

- [ ] Interface in the callee's `Contracts`; DTOs are `sealed record`s; no project references added to `Contracts`
- [ ] Passes the privacy rule (§2); `privacy-review` label on the PR
- [ ] Async + `CancellationToken` if it does I/O
- [ ] Implemented in the callee, registered in `Add<Module>Module`
- [ ] Caller references only `<Callee>.Contracts`
- [ ] Idempotent if a job calls it
- [ ] Architecture + reflection tests pass; integration test for the new method
