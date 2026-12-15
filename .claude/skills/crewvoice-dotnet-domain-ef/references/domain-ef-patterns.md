# Domain, EF Core (PostgreSQL) and Migrations: Complete Reference

---

## 1. Domain entity patterns

### Base types (`BuildingBlocks.Primitives`)

```
Entity<TKey>          → Id, equality by Id. No timestamps, no identity, no domain events.
IAuditable            → opt-in DateTimeOffset CreatedOn/UpdatedOn, set by BaseDbContext
IAnonymousEntity      → marker for employee-related data: no times, no identity, v4 ids
```

```csharp
public abstract class Entity<TKey> : IEquatable<Entity<TKey>> where TKey : notnull
{
    protected Entity() { }
    protected Entity(TKey id) => Id = id;
    public TKey Id { get; protected init; } = default!;
    public bool Equals(Entity<TKey>? other) => other is not null && EqualityComparer<TKey>.Default.Equals(Id, other.Id);
    public override bool Equals(object? obj) => obj is Entity<TKey> e && Equals(e);
    public override int GetHashCode() => EqualityComparer<TKey>.Default.GetHashCode(Id);
}

public interface IAuditable { DateTimeOffset CreatedOn { get; } DateTimeOffset UpdatedOn { get; } }
public interface IAnonymousEntity;
```

### Decision guide

| Scenario | Base |
|---|---|
| HR-managed aggregate root (Survey, Round, Topic) | `Entity<Guid>`, `IAuditable` only if the UI needs times |
| Anonymous aggregate (Participation, ResponseStaging, Response, RoundResult, Item, Reply, OwnerIndex) | `Entity<Guid>, IAnonymousEntity` |
| Child entity (owned by an aggregate, no own lifecycle) | `Entity<Guid>` |
| Immutable grouping, no identity | `record` (value object) |

### Aggregate root (HR-managed)

```csharp
// Surveys.Domain/Rounds/Round.cs
public sealed class Round : Entity<Guid>
{
    private Round() { }

    private Round(Guid id, Guid surveyId, Guid versionId, int roundNo, DateOnly opensOn, DateOnly closesOn) : base(id)
    {
        SurveyId = surveyId;
        VersionId = versionId;
        RoundNo = roundNo;
        OpensOn = opensOn;
        ClosesOn = closesOn;
        State = RoundState.Scheduled;
    }

    public Guid SurveyId { get; private set; }
    public Guid VersionId { get; private set; }
    public int RoundNo { get; private set; }
    public DateOnly OpensOn { get; private set; }
    public DateOnly ClosesOn { get; private set; }
    public RoundState State { get; private set; }
    public int? EligibleEmployeeCount { get; private set; }

    public static Result<Round> Schedule(Guid id, Guid surveyId, Guid versionId, int roundNo, DateOnly opensOn, DateOnly closesOn)
    {
        if (closesOn <= opensOn)
            return Result.Failure<Round>(RoundErrors.CloseBeforeOpen);
        return new Round(id, surveyId, versionId, roundNo, opensOn, closesOn);
    }

    public Result Open(int eligibleEmployeeCount)
    {
        if (State != RoundState.Scheduled) return Result.Failure(RoundErrors.InvalidTransition(State, RoundState.Open));
        EligibleEmployeeCount = eligibleEmployeeCount;
        State = RoundState.Open;
        return Result.Success();
    }

    public Result BeginClosing()      // idempotent: already Closing/Closed is success
    {
        if (State is RoundState.Closing or RoundState.Closed) return Result.Success();
        if (State != RoundState.Open) return Result.Failure(RoundErrors.InvalidTransition(State, RoundState.Closing));
        State = RoundState.Closing;
        return Result.Success();
    }

    public Result MarkClosed()
    {
        if (State == RoundState.Closed) return Result.Success();
        if (State != RoundState.Closing) return Result.Failure(RoundErrors.InvalidTransition(State, RoundState.Closed));
        State = RoundState.Closed;
        return Result.Success();
    }
}

public enum RoundState { Scheduled = 0, Open = 1, Closing = 2, Closed = 3 }
```

### Anonymous entities (Responses)

```csharp
// Responses.Domain/Participation/Participation.cs
/// Temporary. Deleted when the round closes. Proves "this key answered this round" and nothing else.
public sealed class Participation : Entity<Guid>, IAnonymousEntity
{
    private Participation() { }
    private Participation(Guid id, Guid roundId, byte[] partKey, int keyVersion) : base(id)
    {
        RoundId = roundId;
        PartKey = partKey;
        KeyVersion = keyVersion;
    }

    public Guid RoundId { get; private set; }
    public byte[] PartKey { get; private set; } = [];   // HMAC output, never exposed, never logged
    public int KeyVersion { get; private set; }

    public static Participation Record(Guid id, Guid roundId, byte[] partKey, int keyVersion) =>
        new(id, roundId, partKey, keyVersion);
}

// Responses.Domain/Staging/ResponseStaging.cs
/// No key, no time. Shuffled into Response at close, then deleted.
public sealed class ResponseStaging : Entity<Guid>, IAnonymousEntity
{
    private ResponseStaging() { }
    private ResponseStaging(Guid id, Guid roundId, byte[] encryptedPayload) : base(id)
    {
        RoundId = roundId;
        EncryptedPayload = encryptedPayload;
    }

    public Guid RoundId { get; private set; }
    public byte[] EncryptedPayload { get; private set; } = [];

    public static ResponseStaging Create(Guid id, Guid roundId, byte[] encryptedPayload) => new(id, roundId, encryptedPayload);
}
```

`Response` (final, shuffled) has the same shape as `ResponseStaging`. `RoundResult` holds `RoundId` (PK), `ResponseCount`, `AggregateResults` (encrypted or plain JSON totals: totals are not sensitive per person, but they are only read when `ResponseCount ≥ MinimumGroupSize`).

### Anonymous entities (Feedback)

```csharp
public sealed class Item : Entity<Guid>, IAnonymousEntity
{
    private Item() { }
    private Item(Guid id, ItemType type, DateOnly sentOn, byte[] encryptedText) : base(id)
    { Type = type; SentOn = sentOn; EncryptedText = encryptedText; HrUnread = true; }

    public ItemType Type { get; private set; }
    public DateOnly SentOn { get; private set; }         // D-14
    public byte[] EncryptedText { get; private set; } = [];
    public DateOnly? HrOpenedOn { get; private set; }    // drives the employee's "Seen"; set once, never cleared
    public bool HrUnread { get; private set; }           // HR's own "mark as unread"; independent of HrOpenedOn
    public bool Pinned { get; private set; }
    public Guid? TopicId { get; private set; }

    public static Item Send(Guid id, ItemType type, DateOnly today, byte[] encryptedText) => new(id, type, today, encryptedText);
    public void OpenByHr(DateOnly today) { HrOpenedOn ??= today; HrUnread = false; }
    public void MarkUnreadByHr() => HrUnread = true;     // does NOT touch HrOpenedOn
    public void Pin() => Pinned = true;
    public void Unpin() => Pinned = false;
    public void AssignTopic(Guid? topicId) => TopicId = topicId;
}

public enum ItemType { Question = 0, Idea = 1, Comment = 2 }

/// owner_key → encrypted list of item ids. No author column on Item.
public sealed class OwnerIndex : Entity<Guid>, IAnonymousEntity
{
    private OwnerIndex() { }
    private OwnerIndex(Guid id, byte[] ownerKey, int keyVersion, byte[] encryptedItemIds) : base(id)
    { OwnerKey = ownerKey; KeyVersion = keyVersion; EncryptedItemIds = encryptedItemIds; }

    public byte[] OwnerKey { get; private set; } = [];
    public int KeyVersion { get; private set; }
    public byte[] EncryptedItemIds { get; private set; } = [];

    public static OwnerIndex Create(Guid id, byte[] ownerKey, int keyVersion, byte[] encryptedItemIds) =>
        new(id, ownerKey, keyVersion, encryptedItemIds);
    public void Replace(byte[] encryptedItemIds) => EncryptedItemIds = encryptedItemIds;
}
```

**Rules (all entities):** `sealed`; `private Entity() { }` for EF; `private set`; factory/behaviour methods in domain language; ids passed in (UUIDv4 from `IIdGenerator`, never `Guid.CreateVersion7()`); dates from `IClock.Today`.

### Value objects and enums

- Value object = `record`, mapped with `OwnsOne`/`OwnsMany` or `ComplexProperty`.
- Enums: explicit integer values, stored as strings (`HasConversion<string>()`).

---

## 2. EF configuration: `IEntityTypeConfiguration<T>`

One class per entity in `Infrastructure/Persistence/Configurations/`, picked up by `ApplyConfigurationsFromAssembly`. Table/column names are snake_case (via `EFCore.NamingConventions`' `UseSnakeCaseNamingConvention()`, same choice in every module). Never use data annotations on domain entities.

### Anonymous table with a per-round unique key

```csharp
public sealed class ParticipationConfiguration : IEntityTypeConfiguration<Participation>
{
    public void Configure(EntityTypeBuilder<Participation> builder)
    {
        builder.ToTable("participation");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.RoundId).IsRequired();                   // plain uuid, no FK to surveys
        builder.Property(p => p.PartKey).IsRequired().HasColumnType("bytea");
        builder.Property(p => p.KeyVersion).IsRequired();
        builder.HasIndex(p => new { p.RoundId, p.PartKey }).IsUnique();  // duplicate prevention per round
    }
}

public sealed class ResponseStagingConfiguration : IEntityTypeConfiguration<ResponseStaging>
{
    public void Configure(EntityTypeBuilder<ResponseStaging> builder)
    {
        builder.ToTable("response_staging");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.EncryptedPayload).IsRequired().HasColumnType("bytea");
        builder.HasIndex(r => r.RoundId);
        // No timestamp, no sequence/identity column, no default now(): nothing that records order or time.
    }
}
```

### Optimistic concurrency on the owner index (`xmin`)

```csharp
public sealed class OwnerIndexConfiguration : IEntityTypeConfiguration<OwnerIndex>
{
    public void Configure(EntityTypeBuilder<OwnerIndex> builder)
    {
        builder.ToTable("owner_index");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.OwnerKey).IsRequired().HasColumnType("bytea");
        builder.HasIndex(o => o.OwnerKey).IsUnique();
        builder.Property(o => o.EncryptedItemIds).IsRequired().HasColumnType("bytea");
        builder.Property<uint>("xmin").IsRowVersion();   // Npgsql maps this to the xmin system column
    }
}
```

Two concurrent submissions by the same person would otherwise lose an item id. On `DbUpdateConcurrencyException`, reload, re-merge and retry (bounded, e.g. 3 times).

### HR configuration with relationships (same schema only)

```csharp
public sealed class SurveyConfiguration : IEntityTypeConfiguration<Survey>
{
    public void Configure(EntityTypeBuilder<Survey> builder)
    {
        builder.ToTable("survey");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Title).IsRequired().HasMaxLength(200);
        builder.Property(s => s.Description).HasMaxLength(2000);
        builder.Property(s => s.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.ShortLink).HasMaxLength(80);
        builder.HasIndex(s => s.ShortLink).IsUnique();
        builder.HasMany(s => s.Versions).WithOne().HasForeignKey(v => v.SurveyId).OnDelete(DeleteBehavior.Cascade);
    }
}
```

### Column type conventions (PostgreSQL)

| Data | CLR | Column |
|---|---|---|
| Ids | `Guid` | `uuid`, `ValueGeneratedNever()` |
| HMAC keys, ciphertext | `byte[]` | `bytea` |
| Dates for employee-related data | `DateOnly` | `date` |
| HR-only timestamps | `DateTimeOffset` | `timestamptz` |
| Enums | enum | `text` via `HasConversion<string>()` |
| Aggregates / totals | record or `JsonDocument` | `jsonb` |
| Names / titles | `string` | `varchar(200)` |
| Slugs / codes | `string` | `varchar(80)` |
| Free text (HR side only; employee text is encrypted) | `string` | `varchar(4000)` |

---

## 3. DbContext structure

```csharp
// BuildingBlocks.Infrastructure.Persistence
public abstract class BaseDbContext(DbContextOptions options, AuditBuffer auditBuffer, IClock clock)
    : DbContext(options), IUnitOfWork
{
    // No OnModelCreating mapping for audit.hr_action: it is written with plain SQL (OD-3), never through a DbSet.

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // One transaction for the entity changes and the audit insert (use the execution strategy if retries are on).
        await using var tx = Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken) : null;
        foreach (var entry in ChangeTracker.Entries<IAuditable>())   // ONLY opt-in entities
        {
            if (entry.State == EntityState.Added) entry.Property(nameof(IAuditable.CreatedOn)).CurrentValue = clock.UtcNow;
            if (entry.State is EntityState.Added or EntityState.Modified) entry.Property(nameof(IAuditable.UpdatedOn)).CurrentValue = clock.UtcNow;
        }
        var changes = await base.SaveChangesAsync(cancellationToken);
        await auditBuffer.FlushAsync(Database, cancellationToken);   // plain SQL INSERT into audit.hr_action, same connection and transaction
        if (tx is not null) await tx.CommitAsync(cancellationToken);
        return changes;
    }
}
```

```csharp
// Responses.Infrastructure/Persistence/ResponsesDbContext.cs
public sealed class ResponsesDbContext(DbContextOptions<ResponsesDbContext> options, AuditBuffer auditBuffer, IClock clock)
    : BaseDbContext(options, auditBuffer, clock), IResponsesUnitOfWork
{
    public const string Schema = DbSchemas.Responses;   // "responses"

    public DbSet<Participation> Participations => Set<Participation>();
    public DbSet<ResponseStaging> Staging => Set<ResponseStaging>();
    public DbSet<Response> Responses => Set<Response>();
    public DbSet<RoundResult> RoundResults => Set<RoundResult>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ResponsesDbContext).Assembly);
    }
}
```

**Rules:**
- `sealed`; implements `I<Module>UnitOfWork`; `HasDefaultSchema` with the module's schema constant.
- Call `base.OnModelCreating` first, then `ApplyConfigurationsFromAssembly(typeof(<Module>DbContext).Assembly)`.
- `DbSet` only for aggregate roots.
- `BaseDbContext` never stamps entities that don't implement `IAuditable`. The reference template stamped every `AuditableEntity`; that default is removed on purpose.

Registration (in `<Module>Module.cs`):

```csharp
services.AddDbContext<ResponsesDbContext>(opts =>
    opts.UseNpgsql(configuration.GetConnectionString("Responses"),    // responses_app
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", ResponsesDbContext.Schema))
        .UseSnakeCaseNamingConvention());
```

---

## 4. Transactions

### 4.1 Atomic submit: participation + staging (Responses)

`IResponseSubmissionStore` (interface in `Responses.Domain` or `Application`, implemented in Infrastructure):

```csharp
public sealed class ResponseSubmissionStore(ResponsesDbContext db, IIdGenerator ids) : IResponseSubmissionStore
{
    public async Task<Result> SubmitAsync(Guid roundId, ParticipationKey key, ResponseStaging staging,
        ISurveyCatalog surveyCatalog, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Serialise against the close-round job for this round (transaction-scoped lock).
        await PostgresAdvisoryLock.AcquireXactAsync(db, "round", roundId, ct);

        // Re-check under the lock: the close job flips the round to Closing BEFORE taking this lock.
        if (await surveyCatalog.GetOpenRoundAsync(roundId, ct) is null)
            return Result.Failure(ResponseErrors.RoundNotOpen);

        // Check first so the normal duplicate path never raises a unique violation
        // (PostgreSQL logs the violating key value in the error DETAIL).
        if (await db.Participations.AnyAsync(p => p.RoundId == roundId && p.PartKey == key.Value, ct))
            return Result.Failure(ResponseErrors.AlreadyAnswered);

        db.Participations.Add(Participation.Record(ids.NewId(), roundId, key.Value, key.KeyVersion));
        db.Staging.Add(staging);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Result.Failure(ResponseErrors.AlreadyAnswered);   // backstop; never log ex (DETAIL can hold the key)
        }

        await tx.CommitAsync(ct);
        return Result.Success();
    }
}
```

Both rows commit together or neither does. Integration tests cover: duplicate → 409 with one participation row; failure after participation insert → no rows; submit during `Closing` → rejected.

### 4.2 Close-round (Responses), one transaction

```
BEGIN
  pg_advisory_xact_lock('round', roundId)
  IF round_result exists for roundId → COMMIT; return (idempotent)
  load staging rows for roundId → decrypt → aggregate
  insert response rows in cryptographically shuffled order, new UUIDv4 ids, re-encrypted
  delete staging rows for roundId
  delete participation rows for roundId
  insert round_result(round_id, response_count, aggregate_results)
COMMIT
```

See `crewvoice-dotnet-background-jobs` for the job around it and `crewvoice-dotnet-anonymity` for why each step exists.

### 4.3 Advisory lock helper

```csharp
public static class PostgresAdvisoryLock
{
    public static Task AcquireXactAsync(DbContext db, string scope, Guid id, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({scope + ":" + id}, 0))", ct);
}
```

Must be called inside an open transaction; the lock is released at commit/rollback.

---

## 5. Design-time factory

`dotnet ef` needs a factory because Infrastructure has no `Program.cs`.

```csharp
// Responses.Infrastructure/Persistence/ResponsesDbContextFactory.cs
public sealed class ResponsesDbContextFactory : IDesignTimeDbContextFactory<ResponsesDbContext>
{
    public ResponsesDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets(typeof(ResponsesDbContextFactory).Assembly, optional: true)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("Responses")
            ?? throw new InvalidOperationException("Set ConnectionStrings:Responses (user secrets or environment).");

        var options = new DbContextOptionsBuilder<ResponsesDbContext>()
            .UseNpgsql(connectionString, b => b.MigrationsHistoryTable("__EFMigrationsHistory", ResponsesDbContext.Schema))
            .UseSnakeCaseNamingConvention()
            .Options;

        return new ResponsesDbContext(options, new AuditBuffer(), SystemClock.Instance);
    }
}
```

**Critical:** `MigrationsHistoryTable("__EFMigrationsHistory", "<schema>")` in both runtime and design-time registration, or module histories collide.

---

## 6. Migrations

Run from the repo root. Migrations land in `<Module>.Infrastructure/Persistence/Migrations/`.

```bash
# add
dotnet ef migrations add <MigrationName> \
  --project backend/src/Modules/<Module>/<Module>.Infrastructure \
  --startup-project backend/src/Modules/<Module>/<Module>.Infrastructure \
  --context <Module>DbContext --output-dir Persistence/Migrations

# review SQL before committing (always)
dotnet ef migrations script --idempotent \
  --project backend/src/Modules/<Module>/<Module>.Infrastructure \
  --startup-project backend/src/Modules/<Module>/<Module>.Infrastructure \
  --context <Module>DbContext

# apply locally
dotnet ef database update --project ... --startup-project ... --context <Module>DbContext

# remove the last unapplied migration
dotnet ef migrations remove --project ... --startup-project ... --context <Module>DbContext
```

- Migrations **never run at app startup** (decided, PR #12). Each module's migrations are built as an EF migration bundle (`dotnet ef migrations bundle`) and run in the deploy pipeline as `<module>_owner`. Local dev runs the same bundle against the local database.
- The running app connects as `<module>_app` (data access only, no DDL). The `<module>_owner` connection string exists only in the deploy step, never in app configuration.
- Never edit a merged migration; add a new one.
- Review every migration on anonymous tables for: timestamp columns, `DEFAULT now()`, identity/serial columns, FKs to other schemas. All forbidden.

---

## 7. Schemas and roles

- Local schemas and the `<schema>_owner` / `<schema>_app` logins come from `infrastructure/docker/postgres/init/01-modules.sh`; each `_owner` owns its schema, each `_app` has `search_path` set to it and gets data access on whatever the owner creates (default privileges).
- App connection strings use the `_app` login. `crewvoice_admin` is for setup only; `_owner` is for the migration bundle only.
- A module role has no rights on other schemas; integration tests assert this (`crewvoice-dotnet-testing`).
- The HR audit table (`audit.hr_action`) is not mapped by any module `DbContext` and has no module migration. Module `_app` logins have INSERT only on it. Who creates the table is OD-5 (open): see `crewvoice-dotnet-architecture/references/open-decisions.md`.

---

## 8. What belongs where

| Concern | Layer | File |
|---|---|---|
| Entity, factory, behaviour | Domain | `Domain/<Aggregate>/<Aggregate>.cs` |
| Enum | Domain | next to the entity |
| Errors | Domain | `Domain/<Aggregate>/<Aggregate>Errors.cs` |
| Repository / store interface | Domain | `Domain/<Aggregate>/I<Aggregate>Repository.cs` |
| EF configuration | Infrastructure | `Persistence/Configurations/<Entity>Configuration.cs` |
| Repository / store implementation | Infrastructure | `Persistence/<Aggregate>Repository.cs` |
| Design-time factory | Infrastructure | `Persistence/<Module>DbContextFactory.cs` |
| Migrations | Infrastructure | `Persistence/Migrations/` |

---

## 9. Common mistakes

| Mistake | Correct approach |
|---|---|
| Missing `private Entity() { }` | EF needs a parameterless constructor |
| Inheriting a timestamped base class on anonymous data | `Entity<Guid>, IAnonymousEntity`; dates as `DateOnly` |
| `Guid.CreateVersion7()` or `DEFAULT gen_random_uuid()`-ordered ids for anonymous rows | UUIDv4 from `IIdGenerator` (v7 embeds a timestamp) |
| `DbSet` for a child entity | Only aggregate roots |
| Forgetting `base.OnModelCreating` | HR audit mapping is applied there |
| Navigation/FK to another module's table | Plain `uuid` column, checked via Contracts |
| Relying on the unique index for normal duplicate detection | Check first under the advisory lock; the index is the backstop |
| Logging `DbUpdateException` / `PostgresException` details | Map to a `Result` error; log only the SQLSTATE |
| Enum stored as integer | `HasConversion<string>()` |
| Separate `SaveChangesAsync` for participation and staging | One transaction (§4.1) |
| `EnableSensitiveDataLogging()` / `Include Error Detail=true` | Never |
| Editing a merged migration | Add a new migration |
