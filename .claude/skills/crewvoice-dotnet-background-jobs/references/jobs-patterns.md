# Background Jobs: Complete Reference

Packages: `Hangfire.AspNetCore`, `Hangfire.PostgreSql` (Host). Pin versions per `.csproj` (D-17).

---

## 1. Hangfire setup (Host)

```csharp
// backend/src/Host/Jobs/JobsRegistration.cs
public static IServiceCollection AddCrewVoiceJobs(this IServiceCollection services, IConfiguration configuration)
{
    services.AddScoped<OpenDueRoundsJob>();                  // job classes are always registered,
    services.AddScoped<CloseDueRoundsJob>();                 // so tests can resolve and run them directly
    services.AddScoped<CloseRoundJob>();

    if (!configuration.GetValue("Hangfire:Enabled", true))   // false in the Testing environment
        return services;

    services.AddHangfire(cfg => cfg
        .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
        .UseSimpleAssemblyNameTypeSerializer()
        .UseRecommendedSerializerSettings()
        .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(configuration.GetConnectionString("Hangfire"))   // hangfire_app login only,
            new PostgreSqlStorageOptions
            {
                SchemaName = "hangfire",                       // OD-2: own schema, own logins (hangfire_owner / hangfire_app)
                PrepareSchemaIfNecessary = false,              // hangfire_app has no DDL; the owner login creates the tables at deploy time
                InvisibilityTimeout = TimeSpan.FromMinutes(30),
            })
        .WithJobExpirationTimeout(TimeSpan.FromDays(1)));      // keep finished job history short (D-19)

    GlobalJobFilters.Filters.Add(new AutomaticRetryAttribute { Attempts = 5, DelaysInSeconds = [60, 300, 900, 3600, 7200] });
    GlobalJobFilters.Filters.Add(new ScrubExceptionStateFilter());   // §9: no exception text stored

    services.AddHangfireServer(o =>
    {
        o.WorkerCount = 2;                                   // small app; jobs are short
        o.Queues = ["default"];
    });
    return services;
}

public static WebApplication UseCrewVoiceJobs(this WebApplication app)
{
    if (!app.Configuration.GetValue("Hangfire:Enabled", true))
        return app;

    var jobs = app.Services.GetRequiredService<IRecurringJobManager>();
    var tz = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");   // round dates are local dates
    var options = new RecurringJobOptions { TimeZone = tz };

    jobs.AddOrUpdate<OpenDueRoundsJob>("open-due-rounds", j => j.RunAsync(CancellationToken.None), "5 0 * * *", options);
    jobs.AddOrUpdate<CloseDueRoundsJob>("close-due-rounds", j => j.RunAsync(CancellationToken.None), "15 * * * *", options);
    // jobs.AddOrUpdate<SendRemindersJob>(...)   // after the MVP (D-4)
    return app;
}
```

- Hangfire passes a real cancellation token in place of `CancellationToken.None` (server shutdown).
- **Dashboard:** not mapped in production. If the team wants it, map it behind an ops-only policy (not HR) and remember it shows job arguments and state (another reason arguments are ids only).
- Hangfire tables live in their own `hangfire` schema, outside the module schemas, so job data never sits in a module schema (decided, PR #12). The schema, `hangfire_owner` and `hangfire_app` are created by `01-modules.sh` locally. The running app connects as `hangfire_app` (data access only), so it cannot create tables: the tables are created in the deploy step under `hangfire_owner`, never at app startup. How the deploy step runs Hangfire's schema install is not agreed yet: ask before wiring it. Module jobs still reach module data only through Contracts, on each module's own `_app` connection.
- One App Service instance in the MVP. Hangfire's distributed locks make multiple instances safe for the jobs; the advisory lock (§6) protects the submit-vs-close race regardless.

---

## 2. Where jobs live

| Job | Touches | Lives in | Calls |
|---|---|---|---|
| `OpenDueRoundsJob` | Surveys (+ Identity count) | `Surveys.Infrastructure/Jobs/` | Own Application (`OpenRoundCommand`) |
| `CloseDueRoundsJob` (dispatcher) | Surveys | `Host/Jobs/` | `IRoundLifecycle.GetRoundsDueForClosingAsync` |
| `CloseRoundJob(roundId)` | Surveys + Responses | `Host/Jobs/` | `IRoundLifecycle`, `IRoundCloser` (Contracts only) |
| `SendRemindersJob(roundId)` (D-4) | Identity + Responses | `Host/Jobs/` | `IRoundReminderService`, `IParticipationLookup` |

Rules:
- A job that touches one module lives in that module's Infrastructure and goes through its Application layer.
- A job that crosses modules lives in `Host/Jobs/` and uses **only** `*.Contracts` interfaces (architecture test: `Host.Jobs` depends on no module's Application/Domain/Infrastructure).
- Jobs are thin: a loop and contract calls. Business rules stay in the modules.
- Job classes are resolved from DI per execution (Hangfire's ASP.NET Core activator creates a scope).

---

## 3. Round lifecycle

```
Scheduled ──(OpenDueRoundsJob: opens_on ≤ today)──► Open
Open ──(CloseRoundJob step 1: closes_on ≤ today)──► Closing      ← submissions rejected from here
Closing ──(step 2 done)──(CloseRoundJob step 3)──► Closed        ← results readable if n ≥ MinimumGroupSize
```

`OpenDueRoundsJob`:
```csharp
public sealed class OpenDueRoundsJob(IRoundRepository rounds, ISender sender, IClock clock)
{
    [DisableConcurrentExecution(timeoutInSeconds: 600)]
    public async Task RunAsync(CancellationToken ct)
    {
        foreach (var roundId in await rounds.GetIdsDueForOpeningAsync(clock.Today, ct))
            await sender.Send(new OpenRoundCommand(roundId), ct);   // stores eligible count from IEmployeeDirectory
    }
}
```

`Round.Open(...)` returns success only from `Scheduled`, so a rerun skips already-open rounds.

---

## 4. Close-round job

```csharp
// Host/Jobs/CloseDueRoundsJob.cs: dispatcher, one child job per round
public sealed class CloseDueRoundsJob(IRoundLifecycle lifecycle, IBackgroundJobClient jobs, IClock clock)
{
    [DisableConcurrentExecution(timeoutInSeconds: 600)]
    public async Task RunAsync(CancellationToken ct)
    {
        foreach (var roundId in await lifecycle.GetRoundsDueForClosingAsync(clock.Today, ct))   // Open or Closing, due
            jobs.Enqueue<CloseRoundJob>(j => j.RunAsync(roundId, CancellationToken.None));       // argument: a round id only
    }
}

// Host/Jobs/CloseRoundJob.cs
public sealed class CloseRoundJob(IRoundLifecycle lifecycle, IRoundCloser closer)
{
    [DisableConcurrentExecution(timeoutInSeconds: 1800)]
    [AutomaticRetry(Attempts = 10)]
    public async Task RunAsync(Guid roundId, CancellationToken ct)
    {
        await lifecycle.BeginClosingAsync(roundId, ct);   // 1. Surveys: Open → Closing (idempotent)
        await closer.CloseRoundAsync(roundId, ct);        // 2. Responses: one transaction (below), idempotent
        await lifecycle.MarkClosedAsync(roundId, ct);     // 3. Surveys: Closing → Closed (idempotent)
    }
}
```

Responses' `IRoundCloser.CloseRoundAsync` (one transaction):

```csharp
public async Task<RoundCloseOutcome> CloseRoundAsync(Guid roundId, CancellationToken ct)
{
    await using var tx = await db.Database.BeginTransactionAsync(ct);
    await PostgresAdvisoryLock.AcquireXactAsync(db, "round", roundId, ct);   // waits for in-flight submits

    var existing = await db.RoundResults.AsNoTracking().FirstOrDefaultAsync(r => r.RoundId == roundId, ct);
    if (existing is not null)
        return new RoundCloseOutcome(roundId, existing.ResponseCount >= anonymity.Value.MinimumGroupSize);   // already done

    var staging = await db.Staging.Where(s => s.RoundId == roundId).ToListAsync(ct);
    var aggregator = new RoundAggregator();
    await using var session = cipher.BeginSession(EnvelopePurpose.SurveyAnswers);

    foreach (var row in shuffler.Shuffle(staging))               // IShuffler: RandomNumberGenerator Fisher–Yates; seeded fake in tests
    {
        var plaintext = await cipher.DecryptAsync(row.EncryptedPayload, EnvelopePurpose.SurveyAnswers, roundId, ct);
        aggregator.Add(plaintext.Span);
        db.Responses.Add(Response.Create(ids.NewId(), roundId, session.Encrypt(plaintext, roundId)));
        CryptographicOperations.ZeroMemory(plaintext.Span);
    }

    db.Staging.RemoveRange(staging);
    await db.Participations.Where(p => p.RoundId == roundId).ExecuteDeleteAsync(ct);
    db.RoundResults.Add(RoundResult.Create(roundId, staging.Count, aggregator.ToJson()));

    await db.SaveChangesAsync(ct);
    await tx.CommitAsync(ct);
    return new RoundCloseOutcome(roundId, staging.Count >= anonymity.Value.MinimumGroupSize);
}
```

Why the order matters:
- Step 1 before step 2: once the round is `Closing`, any submit that gets the advisory lock after the close transaction sees "not open" and is rejected; any submit that holds the lock first finishes before the close reads staging.
- Step 2 is all-or-nothing: a crash leaves staging and participation untouched and the retry starts over.
- Step 3 after step 2: `Closed` means results exist.
- No notification or log line names counts below the threshold.

---

## 5. Batching

- **One round per job.** The dispatcher fans out; a failing round doesn't block others, and each retry is small.
- **Within a round**, Crew Voice volumes are small (hundreds of answers), so the close transaction loads the round's staging rows at once. If a round ever exceeds a few thousand rows, stream with `AsAsyncEnumerable()` and add rows in chunks, still inside **one** transaction: splitting the transaction would break the atomic shuffle.
- **Graph** results are paged (`OdataNextLink`), never loaded into one list beyond what the job needs.
- **Teams** sends (D-4) are throttled (e.g. a small `Parallel.ForEachAsync` with `MaxDegreeOfParallelism = 4`) and respect 429 `Retry-After`.

---

## 6. Concurrency

| Risk | Guard |
|---|---|
| Same recurring job twice at once | `[DisableConcurrentExecution(timeout)]` (Hangfire distributed lock) |
| Same round closed by two jobs | `[DisableConcurrentExecution]` on `CloseRoundJob` + advisory lock + "result exists → done" |
| Submit racing close | Round state flipped first; both submit and close take `pg_advisory_xact_lock(hash("round:{id}"))`; submit re-checks state under the lock |
| Two sends updating one owner index | `xmin` concurrency token + retry (not a job concern, but the same idea) |

Advisory lock keys: `hashtextextended('round:' || id, 0)`, transaction-scoped (`pg_advisory_xact_lock`), so they can't leak past a crash.

---

## 7. Idempotency and retries

| Step | Idempotent because |
|---|---|
| `Round.Open` | Only from `Scheduled` |
| `BeginClosingAsync` | `Closing`/`Closed` → no-op |
| `CloseRoundAsync` | `round_result` exists → no-op; otherwise one transaction |
| `MarkClosedAsync` | `Closed` → no-op |
| Reminders (D-4) | Sending twice is tolerable but avoided by a per-round "sent on" date in Surveys (no per-person record) |

- `AutomaticRetry` with growing delays. After the last attempt the job goes to *Failed*; an alert fires from App Insights (`crewvoice-dotnet-audit-observability`).
- Retries rerun the **whole** job; that's why every step must be a no-op when already done.
- Never catch and swallow exceptions to "make it pass": a swallowed close failure leaves participation in place.

---

## 8. Reminder job (after the MVP, D-4)

Diagram A: in the MVP. Diagram B and the rules: after the MVP, not built without a spec (D-4).

```csharp
public sealed class SendRemindersJob(IRoundReminderService reminders, IParticipationLookup participation)
{
    [DisableConcurrentExecution(timeoutInSeconds: 1800)]
    public async Task RunAsync(Guid roundId, CancellationToken ct)
    {
        await reminders.SendRemindersAsync(roundId,
            (key, token) => participation.HasAnsweredAsync(roundId, key, token), ct);
    }
}
```

Inside Identity: page through employees (Graph) → compute each `part_key` in memory → ask `hasAnswered` → send the **same** message to those who haven't via the Teams bot → return only a count. Nothing is stored or logged about who was reminded. HR never sees who.

---

## 9. Privacy rules for jobs

- Arguments: ids (round id) or none. Hangfire stores arguments in its tables and shows them in the dashboard.
- **Exception state:** Hangfire stores the exception message and stack trace in its state data. Exceptions can carry content (e.g. a PostgreSQL error DETAIL with a key value). Add a filter that replaces stored exception details with the exception **type** only:

```csharp
public sealed class ScrubExceptionStateFilter : IElectStateFilter
{
    public void OnStateElection(ElectStateContext context)
    {
        if (context.CandidateState is FailedState failed)
            context.CandidateState = new FailedState(new JobFailedException(failed.Exception.GetType().Name))
            { Reason = failed.Exception.GetType().Name };
    }
}
public sealed class JobFailedException(string type) : Exception($"Job failed with {type}");
```

- Log job start/finish with the job name and round id only, at `Information` or below in production; failures at `Warning`/`Error` with the exception **type**.
- Jobs never set or impersonate a user.
- Notifications are audience-wide and never contain content (rules: `anonymity.md`).

---

## 10. Testing jobs

- Unit: a job class with fake contracts. Assert call order (`BeginClosing` → `CloseRound` → `MarkClosed`) and that a rerun is a no-op.
- Integration (real PostgreSQL, `crewvoice-dotnet-testing`):
  - close with N staging rows → N responses, 0 staging, 0 participation, one `round_result`
  - run close twice → same state, no duplicates
  - crash between decrypt and commit (throwing fake cipher) → nothing changed
  - submit after `BeginClosing` → rejected; concurrent submit + close → either the answer is in the results or the submit was rejected, never "participation without answer"
  - responses are not in staging order (seeded RNG injected for the test)
  - below the threshold → `ResultsReleased == false`, results query returns no numbers
- Call job methods directly in tests; don't run a Hangfire server in unit tests.
