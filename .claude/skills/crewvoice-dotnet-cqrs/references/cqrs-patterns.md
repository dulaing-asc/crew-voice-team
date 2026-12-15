# CQRS Patterns: Complete Reference

Namespaces used below (proposed; the code doesn't exist yet):

| Namespace | Project | Holds |
|---|---|---|
| `BuildingBlocks.Primitives` | `BuildingBlocks.Primitives` (tiny; Domain may reference it) | `Entity<TKey>`, `IAuditable`, `IAnonymousEntity`, `Results/*`, `Persistence/IRepository` |
| `BuildingBlocks.Application.*` | `BuildingBlocks` | `Messaging/*`, `Persistence/IUnitOfWork`, `Behaviors/*`, `Audit/IAuditLog`, `Time/IClock`, `Time/IIdGenerator`, `Extensions/AddApplication` |

---

## 1. CQRS type hierarchy

### Interfaces (`BuildingBlocks.Application.Messaging`)

```
ICommand                           → write, no return value  → IRequest<Result>
ICommand<TResponse>                → write, returns data      → IRequest<Result<TResponse>>
IQuery<TResponse>                  → read, always returns     → IRequest<Result<TResponse>>

ICommandHandler<TCommand>          → handles ICommand
ICommandHandler<TCommand, TRes>    → handles ICommand<TRes>
IQueryHandler<TQuery, TRes>        → handles IQuery<TRes>
```

```csharp
public interface ICommand : IRequest<Result>;
public interface ICommand<TResponse> : IRequest<Result<TResponse>>;
public interface IQuery<TResponse> : IRequest<Result<TResponse>>;

public interface ICommandHandler<in TCommand> : IRequestHandler<TCommand, Result> where TCommand : ICommand;
public interface ICommandHandler<in TCommand, TResponse> : IRequestHandler<TCommand, Result<TResponse>>
    where TCommand : ICommand<TResponse>;
public interface IQueryHandler<in TQuery, TResponse> : IRequestHandler<TQuery, Result<TResponse>>
    where TQuery : IQuery<TResponse>;
```

**Rule:** commands change state, queries only read. Never mix. MediatR version/licence is D-16; the interfaces keep the dispatcher swappable.

---

## 2. Command: definition

File: `Application/<Feature>/<Action><Entity>/<Action><Entity>Command.cs`

```csharp
// HR-side write that returns the new id
public sealed record CreateSurveyCommand(string Title, string? Description, SurveyKind Kind, int RatingScale)
    : ICommand<Guid>;

// Employee-side write with no body in the response
public sealed record SubmitResponseCommand(Guid SurveyId, Guid RoundId, IReadOnlyList<AnswerInput> Answers)
    : ICommand;

public sealed record AnswerInput(Guid QuestionId, int? Rating, Guid? OptionId, string? Text);
```

- Always `sealed record`, positional parameters = input data, no logic.
- **A command never carries the caller's identity.** Identity-derived values (participation key, owner key, HR actor) are fetched inside the handler from Identity's Contracts, so they never sit in the request object that pipeline behaviours see.

---

## 3. Command handler: definition

File: `Application/<Feature>/<Action><Entity>/<Action><Entity>CommandHandler.cs`

### Simple: HR-managed configuration, audited

```csharp
public sealed class CreateSurveyCommandHandler(
    ISurveyRepository surveyRepository,
    ISurveysUnitOfWork unitOfWork,
    IIdGenerator ids,
    IAuditLog auditLog) : ICommandHandler<CreateSurveyCommand, Guid>
{
    public async Task<Result<Guid>> Handle(CreateSurveyCommand command, CancellationToken cancellationToken)
    {
        var surveyResult = Survey.Create(ids.NewId(), command.Title, command.Description, command.Kind, command.RatingScale);
        if (surveyResult.IsFailure)
            return Result.Failure<Guid>(surveyResult.Error);

        surveyRepository.Add(surveyResult.Value);
        auditLog.Record(AuditAction.SurveyCreated, $"survey:{surveyResult.Value.Id}");
        await unitOfWork.SaveChangesAsync(cancellationToken);   // survey + audit row, one transaction
        return surveyResult.Value.Id;                           // implicit TValue → Result<TValue>
    }
}
```

### Failure path

```csharp
public sealed class PublishSurveyVersionCommandHandler(
    ISurveyRepository surveyRepository,
    ISurveysUnitOfWork unitOfWork,
    IAuditLog auditLog) : ICommandHandler<PublishSurveyVersionCommand>
{
    public async Task<Result> Handle(PublishSurveyVersionCommand command, CancellationToken cancellationToken)
    {
        var survey = await surveyRepository.GetByIdAsync(command.SurveyId, cancellationToken);
        if (survey is null)
            return Result.Failure(SurveyErrors.NotFound(command.SurveyId));

        var result = survey.PublishVersion(command.VersionId);
        if (result.IsFailure)
            return result;

        auditLog.Record(AuditAction.SurveyVersionPublished, $"survey:{survey.Id}");
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
```

### Cross-module: calls other modules' Contracts (replaces "publish an integration event")

```csharp
public sealed class SubmitResponseCommandHandler(
    ISurveyCatalog surveyCatalog,                       // Surveys.Contracts
    IParticipationKeys participationKeys,        // Identity.Contracts
    IEnvelopeCipher cipher,                             // BuildingBlocks crypto
    IResponseSubmissionStore store,                     // Responses.Domain → Infrastructure (atomic write)
    IIdGenerator ids) : ICommandHandler<SubmitResponseCommand>
{
    public async Task<Result> Handle(SubmitResponseCommand command, CancellationToken cancellationToken)
    {
        var round = await surveyCatalog.GetOpenRoundAsync(command.RoundId, cancellationToken);
        if (round is null || round.SurveyId != command.SurveyId)
            return Result.Failure(ResponseErrors.RoundNotOpen);

        var answers = AnswerSet.Create(round.Questions, command.Answers);   // validates against the questions
        if (answers.IsFailure)
            return Result.Failure(answers.Error);

        var partKey = await participationKeys.ForRoundAsync(command.RoundId, cancellationToken);
        var payload = await cipher.EncryptAsync(answers.Value.ToPaddedBytes(), EnvelopePurpose.SurveyAnswers,
            associatedData: command.RoundId, cancellationToken);

        // participation + staging in ONE transaction, round re-checked under an advisory lock
        return await store.SubmitAsync(command.RoundId, partKey, ResponseStaging.Create(ids.NewId(), command.RoundId, payload),
            surveyCatalog, cancellationToken);
    }
}
```

Full submit design: `crewvoice-dotnet-anonymity` §3 and `crewvoice-dotnet-domain-ef` §4.

**Checklist:**
- [ ] `ICommandHandler`, not `IRequestHandler`; `sealed class`; primary constructor
- [ ] Only the module's own `I<Module>UnitOfWork`; never another module's
- [ ] One `SaveChangesAsync` per command (one transaction)
- [ ] Cross-module work through `<Other>.Contracts` only, awaited
- [ ] `IAuditLog.Record(...)` for every HR action, before `SaveChangesAsync`
- [ ] `Result.Failure(...)` for expected failures; exceptions only for bugs/infrastructure
- [ ] No `ILogger` calls with request data, keys, identities or plaintext

---

## 4. Query: definition

File: `Application/<Feature>/Get<Entity>/Get<Entity>Query.cs`

```csharp
public sealed record GetSurveysQuery : IQuery<List<SurveySummaryResponse>>;

public sealed record GetRoundResultsQuery(Guid SurveyId, Guid RoundId) : IQuery<RoundResultsResponse>;

// Response DTOs co-located with the query
public sealed record SurveySummaryResponse(Guid Id, string Title, string Kind, int RoundCount);

public sealed record RoundResultsResponse(
    Guid RoundId,
    bool Released,                                  // false below the minimum group size
    int? ResponseCount,                             // null when not released: no partial numbers
    IReadOnlyList<QuestionResultResponse> Questions,
    IReadOnlyList<string> WrittenAnswers);          // shuffled order, never linked to other answers of the same person
```

- Always `sealed record`; flat DTOs; no domain objects leak out.
- Never expose participation keys, owner keys, `key_version` or encrypted payloads.

---

## 5. Query handler: definition

### Simple: manual projection (default)

```csharp
public sealed class GetSurveysQueryHandler(ISurveyRepository surveyRepository)
    : IQueryHandler<GetSurveysQuery, List<SurveySummaryResponse>>
{
    public async Task<Result<List<SurveySummaryResponse>>> Handle(GetSurveysQuery query, CancellationToken cancellationToken)
    {
        var surveys = await surveyRepository.GetAllAsync(cancellationToken);
        return surveys.Select(s => new SurveySummaryResponse(s.Id, s.Title, s.Kind.ToString(), s.Rounds.Count)).ToList();
    }
}
```

### Threshold-guarded

```csharp
public sealed class GetRoundResultsQueryHandler(
    IRoundResultRepository results,
    IOptions<AnonymityOptions> anonymity) : IQueryHandler<GetRoundResultsQuery, RoundResultsResponse>
{
    public async Task<Result<RoundResultsResponse>> Handle(GetRoundResultsQuery query, CancellationToken cancellationToken)
    {
        var result = await results.GetByRoundIdAsync(query.RoundId, cancellationToken);
        if (result is null)
            return Result.Failure<RoundResultsResponse>(ResponseErrors.ResultsNotAvailable);   // round not closed yet

        if (result.ResponseCount < anonymity.Value.MinimumGroupSize)
            return RoundResultsResponse.NotReleased(query.RoundId);   // no counts, no partial totals

        return await result.ToResponseAsync(cancellationToken);       // decrypts aggregates + shuffled written answers
    }
}
```

---

## 6. Result / Error pattern

### Result factories (`BuildingBlocks.Primitives.Results`)
```csharp
Result.Success()                     // void success
Result.Failure(error)                // void failure
Result.Success<T>(value)             // explicit success with value
Result.Failure<T>(error)             // typed failure
return value;                        // implicit TValue → Result<TValue>
```

### Error factories
```csharp
Error.Validation("Surveys.TitleRequired", "Title is required.")
Error.NotFound("Surveys.SurveyNotFound", $"Survey '{id}' was not found.")
Error.Conflict("Responses.AlreadyAnswered", "You have already answered this round.")
Error.Forbidden("Feedback.NotAllowed", "...")   // rarely used, see below
Error.Failure("Responses.CloseFailed", "...")
```

### Error class per aggregate (`Domain/<Aggregate>/<Aggregate>Errors.cs`)
```csharp
public static class ResponseErrors
{
    public static readonly Error RoundNotOpen =
        Error.Validation("Responses.RoundNotOpen", "This round is not open.");
    public static readonly Error AlreadyAnswered =
        Error.Conflict("Responses.AlreadyAnswered", "You have already answered this round.");
    public static readonly Error ResultsNotAvailable =
        Error.NotFound("Responses.ResultsNotAvailable", "Results are available after the round closes.");
}
```

**Conventions:**
- Codes are `<Module>.<PascalCaseDescription>`.
- Messages are fixed text or contain only non-sensitive ids (survey, round, item ids). **Never** interpolate answers, feedback text, keys, `oid`s, names or emails: errors reach `ProblemDetails` and logs.
- For "not yours" on employee-owned resources (feedback items), return `NotFound`, not `Forbidden`, so existence isn't revealed.

---

## 7. Entity base types: decision guide

### Hierarchy (`BuildingBlocks.Primitives`)
```
Entity<TKey>        → Id + equality only. No CreatedAt/UpdatedAt, no CreatedBy, no domain events.
  + IAuditable      → opt-in CreatedOn/UpdatedOn, set by BaseDbContext. HR-managed config only.
  + IAnonymousEntity → marker. Tests assert: no DateTime/DateTimeOffset/TimeOnly properties,
                       no identity-like properties (Oid, UserId, Email, Upn, Name of a person), v4 ids.
```

The reference template's `AuditableGuidEntity` (timestamps inherited by default) is **deliberately not used**. A base class that adds timestamps to every entity would silently add per-row times to anonymous data.

| Use | Base |
|---|---|
| HR-managed configuration (Survey, SurveyVersion, Question, Round, Topic) | `Entity<Guid>` (+ `IAuditable` if timestamps are needed) |
| Employee-related data (Participation, ResponseStaging, Response, RoundResult, Item, Reply, OwnerIndex) | `Entity<Guid>` + `IAnonymousEntity`; dates as `DateOnly` only |
| Child entity owned by an aggregate | `Entity<Guid>` |
| No identity, just data | C# `record` (value object) |

### Entity pattern
```csharp
public sealed class Survey : Entity<Guid>, IAuditable
{
    private readonly List<SurveyVersion> _versions = [];

    private Survey() { }   // EF Core

    private Survey(Guid id, string title, string? description, SurveyKind kind, int ratingScale) : base(id)
    {
        Title = title;
        Description = description;
        Kind = kind;
        RatingScale = ratingScale;
    }

    public string Title { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public SurveyKind Kind { get; private set; }
    public int RatingScale { get; private set; }
    public DateTimeOffset CreatedOn { get; private set; }   // HR config: timestamps allowed
    public DateTimeOffset UpdatedOn { get; private set; }
    public IReadOnlyList<SurveyVersion> Versions => _versions.AsReadOnly();

    public static Result<Survey> Create(Guid id, string title, string? description, SurveyKind kind, int ratingScale)
    {
        if (string.IsNullOrWhiteSpace(title))
            return Result.Failure<Survey>(SurveyErrors.TitleRequired);
        if (ratingScale is < 2 or > 10)
            return Result.Failure<Survey>(SurveyErrors.InvalidRatingScale);
        return new Survey(id, title.Trim(), description, kind, ratingScale);
    }

    public Result PublishVersion(Guid versionId) { /* business rules */ return Result.Success(); }
}
```

**Rules:** `sealed class`; `private Entity() { }` for EF; `private set`; `static Create(...)` returns `Result<T>`; behaviour methods use domain language; ids passed in from `IIdGenerator` (UUIDv4).

---

## 8. Domain events

Not part of the MVP building blocks. The reference template's `DomainEvent` carries `OccurredOn`, a timestamp, and its outbox exists to feed a broker that Crew Voice doesn't have.

- Within a module, call the follow-up logic explicitly in the handler, inside the same unit of work.
- Across modules, call the other module's Contracts (in the request) or let a Hangfire job do it (`crewvoice-dotnet-background-jobs`).
- If in-module events are added later: dispatch in-process after commit, and keep them free of timestamps and identities for anonymous aggregates.

---

## 9. Repository pattern

### Interface (`Domain/<Aggregate>/I<Aggregate>Repository.cs`)
```csharp
public interface ISurveyRepository : IRepository<Survey, Guid>   // GetByIdAsync, Add, Remove
{
    Task<List<Survey>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<Survey?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);
}
```

### Implementation (`Infrastructure/Persistence/<Aggregate>Repository.cs`)
```csharp
public sealed class SurveyRepository(SurveysDbContext context)
    : BaseRepository<Survey, Guid, SurveysDbContext>(context), ISurveyRepository
{
    public async Task<List<Survey>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await DbSet.AsNoTracking().Include(s => s.Versions).ToListAsync(cancellationToken);

    public async Task<Survey?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) =>
        await DbSet.FirstOrDefaultAsync(s => s.ShortLink == slug, cancellationToken);
}
```

**Rules:** own module's `DbSet`s only; no `SaveChanges` inside repositories (the UoW does it); `AsNoTracking()` for read paths. Anonymous repositories never offer "order by insertion" or "latest N" queries.

---

## 10. Unit of work

```csharp
// BuildingBlocks.Application.Persistence
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

// <Module>.Application/Abstractions
public interface ISurveysUnitOfWork : IUnitOfWork;

// <Module>.Infrastructure: SurveysDbContext : BaseDbContext, ISurveysUnitOfWork
services.AddScoped<ISurveysUnitOfWork>(sp => sp.GetRequiredService<SurveysDbContext>());
```

- Commands that persist → inject `I<Module>UnitOfWork`; queries never do.
- `BaseDbContext.SaveChangesAsync` sets `IAuditable` timestamps (only those) and inserts pending HR audit rows with plain SQL on the same connection and transaction (the audit table is not mapped in any `DbContext`).

---

## 11. FluentValidation

Validators are discovered by `AddApplication(...)` and run by `ValidationBehavior` before the handler.

```csharp
public sealed class SubmitResponseCommandValidator : AbstractValidator<SubmitResponseCommand>
{
    public SubmitResponseCommandValidator()
    {
        RuleFor(x => x.RoundId).NotEmpty();
        RuleFor(x => x.Answers).NotEmpty().Must(a => a.Count <= 100);
        RuleForEach(x => x.Answers).ChildRules(a =>
            a.RuleFor(x => x.Text).MaximumLength(4000));
    }
}
```

**Privacy:** `ValidationBehavior` returns errors with the property name and a fixed message. It never echoes `AttemptedValue`; that would put answer text into the response and possibly logs.

---

## 12. Pipeline behaviours

| Behaviour | Does | Must not |
|---|---|---|
| `ValidationBehavior<TRequest,TResponse>` | Runs validators; returns `Result.Failure(Error.Validation(...))` | Echo attempted values |
| `RequestLoggingBehavior<TRequest,TResponse>` | Logs request **type name**, duration and error **code** on failure, at `Debug`/`Warning` | Log the request or response object, error messages with data, or anything at `Information` per request in production |

```csharp
public sealed class RequestLoggingBehavior<TRequest, TResponse>(ILogger<RequestLoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull where TResponse : Result
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var response = await next(ct);
        if (response.IsFailure)
            Log.RequestFailed(logger, typeof(TRequest).Name, response.Error.Code, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return response;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "{RequestName} failed with {ErrorCode} after {ElapsedMs} ms")]
        public static partial void RequestFailed(ILogger logger, string requestName, string errorCode, double elapsedMs);
    }
}
```

The reference template's `LoggingBehavior` logged every request and response. Not here: commands contain answers and feedback text.

---

## 13. Mapping

- Default: manual projection (`new Dto(...)`). DTOs are small and explicit mapping makes it obvious what leaves the module.
- Mapster is acceptable for HR-side configuration DTOs (surveys, questions) with many fields. Never map anonymous entities wholesale (`Adapt<T>()` would copy any new field, including keys, straight into a response).

---

## 14. Folder conventions

```
<Module>.Application/
  Abstractions/
    I<Module>UnitOfWork.cs
  Surveys/
    CreateSurvey/
      CreateSurveyCommand.cs
      CreateSurveyCommandHandler.cs
      CreateSurveyCommandValidator.cs
    GetSurveys/
      GetSurveysQuery.cs
      GetSurveysQueryHandler.cs
  Contracts/
    SurveyCatalog.cs                 ← implementation of Surveys.Contracts.ISurveyCatalog
  AssemblyReference.cs
```

---

## 15. From requirement to types

| Question | Decision |
|---|---|
| Identity and lifecycle? | Aggregate root (`Entity<Guid>`) |
| Is it about what an employee said, answered or did? | `IAnonymousEntity`; apply `crewvoice-dotnet-anonymity` |
| Owned by an aggregate? | Child entity (`Entity<Guid>`) |
| Data with no identity? | Value object (`record`) |
| Another module needs data or an action from this one? | Method on this module's Contracts (`crewvoice-dotnet-module-contracts`) |
| Must happen later or on a schedule? | Hangfire job (`crewvoice-dotnet-background-jobs`) |
| Changes state? | Command |
| Only reads? | Query |
| Can fail for business reasons? | `Result.Failure(...)` |
| Input from outside? | FluentValidation validator |
| HR did it? | `IAuditLog.Record(...)` in the same unit of work |

### Example: "HR pins a feedback item"

1. `Item.Pin()` behaviour method in `Feedback.Domain`
2. `PinItemCommand(Guid ItemId) : ICommand` + handler (loads item, pins, audits, saves)
3. `IAuditLog.Record(AuditAction.ItemPinned, $"item:{itemId}")`
4. Endpoint in the HR group (`crewvoice-dotnet-endpoints`), `Policies.Hr`
5. Tests: unit (domain), integration (endpoint + audit row in the same transaction), authorization (employee → 403)
