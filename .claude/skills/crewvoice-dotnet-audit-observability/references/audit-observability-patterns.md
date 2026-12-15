# Audit Logging and Observability: Complete Reference

---

## 1. `IAuditLog`

```csharp
// BuildingBlocks.Application.Audit
public interface IAuditLog
{
    /// Records an HR action. Inserted into audit.hr_action on the module's own connection and
    /// transaction when the module's SaveChangesAsync runs, so it commits or rolls back with the action.
    void Record(AuditAction action, string target);
}

public enum AuditAction
{
    SurveyCreated, SurveyVersionPublished, RoundScheduled, RoundCancelled,
    ResultsViewed, ResultsExported,
    ItemOpened, ItemMarkedUnread, ItemPinned, ItemUnpinned, ItemTopicAssigned, ItemReplied, InboxExported,
    TopicCreated, TopicRenamed
}
```

**Decided (PR #12, OD-3):** the row is written with **plain SQL on the module's own connection and transaction**. No module `DbContext` maps `audit.hr_action` (no `DbSet`, no entity configuration, no migration in any module). Every module's `_app` login has `INSERT` only on the table (no `SELECT`, `UPDATE`, `DELETE`) and a trigger rejects `UPDATE` and `DELETE`. The app generates the row id, so the insert has **no `RETURNING`** (that would need `SELECT`).

Implementation (`BuildingBlocks.Infrastructure.Audit`). `Record` only buffers; `BaseDbContext.SaveChangesAsync` writes the buffered rows through the same context:

```csharp
public sealed class AuditBuffer
{
    private readonly List<HrActionRecord> _pending = [];
    internal void Add(HrActionRecord record) => _pending.Add(record);

    // Called by BaseDbContext.SaveChangesAsync, after base.SaveChangesAsync, inside the same transaction.
    public async Task FlushAsync(DatabaseFacade database, CancellationToken ct)
    {
        foreach (var r in _pending)
        {
            await database.ExecuteSqlAsync(
                $"""
                INSERT INTO audit.hr_action (id, hr_oid, hr_name, action, target, performed_at)
                VALUES ({r.Id}, {r.HrOid}, {r.HrName}, {r.Action}, {r.Target}, {r.PerformedAt})
                """, ct);                                   // interpolated = parameters, never string concat
        }
        _pending.Clear();
    }
}

// BuildingBlocks.Application.Audit: implemented by the Identity module (same object as ICurrentUser.HrActor)
public interface IHrActorAccessor
{
    (Guid HrOid, string DisplayName) GetHrActor();       // throws if the caller is not HR or HR Admin
}

internal sealed class AuditLog(AuditBuffer buffer, IHrActorAccessor hrActor, IClock clock) : IAuditLog
{
    public void Record(AuditAction action, string target)
    {
        var actor = hrActor.GetHrActor();                 // only HR actions are audited
        buffer.Add(new HrActionRecord(Guid.NewGuid(), actor.HrOid, actor.DisplayName, action.ToString(),
            AuditTarget.Validate(target), clock.UtcNow));
    }
}

// Scoped, so one request = one buffer, flushed by whichever module DbContext saves.
services.AddScoped<AuditBuffer>();
services.AddScoped<IAuditLog, AuditLog>();
```

`HrActionRecord` is a plain record, **not** an EF entity. `IHrActorAccessor` lives in BuildingBlocks and Identity implements it, because `backend-modules.md` forbids BuildingBlocks from referencing a module (so it can't use `Identity.Contracts.ICurrentUser`).

### Target format

`"<type>:<id>"` with resource ids only: `survey:{guid}`, `round:{guid}`, `item:{guid}`, `topic:{guid}`, `export:round:{guid}`. `AuditTarget.Validate` rejects anything else (regex `^[a-z]+(:[a-z]+)?:[0-9a-f-]{36}$`).

**Never** in an audit row: employee identity, participation/owner keys, item text, reply text, answers, search terms, filter values that could describe a person.

### Same transaction

The command handler calls `Record(...)` and then `unitOfWork.SaveChangesAsync()`. In `BaseDbContext.SaveChangesAsync`:

```csharp
public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
{
    // One explicit transaction around the entity changes and the audit insert (use the execution
    // strategy's ExecuteAsync if retries are enabled). ExecuteSqlAsync joins the context's current transaction.
    await using var tx = Database.CurrentTransaction is null
        ? await Database.BeginTransactionAsync(ct) : null;
    var changes = await base.SaveChangesAsync(ct);
    await auditBuffer.FlushAsync(Database, ct);
    if (tx is not null) await tx.CommitAsync(ct);
    return changes;
}
```

If the action fails or the insert fails, both roll back: the action never succeeds without its log row. This is why OD-3 chose a single database transaction over an outbox or an async write. A handler that saves through two contexts is a design error (see `crewvoice-dotnet-module-contracts` §6).

Read-only HR actions that should be audited (`ResultsViewed`, exports): the query handler records and calls a minimal `SaveChangesAsync` on its module's UoW. Ask whether views must be audited; diagram B audits "every HR action".

### Reading the log (HR Admin)

HR Admin reads the log through the separate **SELECT-only `audit_app` login** (`/api/admin/*`, role `CrewVoice.HRAdmin`), never through a module login. Use plain SQL with that connection string. Where this read code lives (there is no Audit module project) is part of the open point OD-5: ask before building it.

---

## 2. Audit table and storage

```
hr_action
  id            uuid  PK           ← generated by the app (no RETURNING)
  hr_oid        uuid               ← HR person, accountable on purpose
  hr_name       varchar(200)
  action        varchar(60)
  target        varchar(120)
  performed_at  timestamptz        ← HR data: full timestamp is fine
```

| Part | Decision |
|---|---|
| Schema and owner | `audit`, owned by `audit_owner` (`01-modules.sh` creates the schema, the logins and default privileges) |
| Module logins (`surveys_app`, `responses_app`, `feedback_app`) | `USAGE` on `audit` and `INSERT` on `hr_action` only |
| `audit_app` | `SELECT` only (HR Admin reads) |
| Append-only | No `UPDATE`, `DELETE` or `TRUNCATE` grants, **and** a trigger that rejects `UPDATE`, `DELETE` and `TRUNCATE` (also for the owner) |
| Mapping | No module `DbContext` maps the table. No module migration touches it |
| **Open (OD-5)** | **Who creates the table, trigger and grants.** The interim draft proposes a plain SQL migration run by the deploy pipeline as `audit_owner`. Not approved: do not add the table or a migration to the repo until it is |

`BaseDbContext` and tests may assume the table exists in an integration database only after OD-5 is settled; until then a test can create it as `audit_owner` in its own setup (see `crewvoice-dotnet-testing`).

---

## 3. What to audit

| Audit | Don't audit |
|---|---|
| Every HR create/update/delete on surveys, versions, rounds, topics | Employee actions (submit, send feedback, read My voice): auditing them would create a who-did-what record |
| HR opening/pinning/unread/topic/reply on items | Background jobs (they have no user; their effect is visible in data) |
| HR viewing or exporting results and the inbox (if decided) | Authentication events (Entra already logs sign-ins) |

---

## 4. Application Insights / OpenTelemetry

Package: `Azure.Monitor.OpenTelemetry.AspNetCore` (Host). Pin per `.csproj`.

```csharp
// BuildingBlocks.Infrastructure/Observability/TelemetryRegistration.cs
public static IServiceCollection AddCrewVoiceTelemetry(this IServiceCollection services, IConfiguration configuration)
{
    services.AddOpenTelemetry()
        .UseAzureMonitor(o =>
        {
            o.ConnectionString = configuration["ApplicationInsights:ConnectionString"];
            o.SamplingRatio = 1.0f;                     // low volume; errors must not be sampled away
            o.EnableLiveMetrics = false;                // live metrics stream request details
        })
        .WithTracing(t => t
            .AddProcessor(new ScrubbingActivityProcessor()))
        .ConfigureResource(r => r.AddService("crewvoice-api"));

    services.Configure<AspNetCoreTraceInstrumentationOptions>(o =>
    {
        o.RecordException = false;                      // exception messages can carry content
        o.EnrichWithHttpRequest = (activity, _) => { activity.SetTag("url.query", null); activity.SetTag("client.address", null); };
    });

    services.AddLogging(l => l.AddFilter<OpenTelemetryLoggerProvider>("", LogLevel.Warning));   // Warning+ to App Insights
    return services;
}
```

### Scrubbing processor (traces)

```csharp
public sealed class ScrubbingActivityProcessor : BaseProcessor<Activity>
{
    private static readonly string[] DropTags =
        ["client.address", "http.client_ip", "enduser.id", "enduser.role", "user_agent.original",
         "url.query", "url.full", "db.statement", "db.query.text", "http.request.header.authorization"];

    private static readonly Regex SensitiveName = new("(oid|email|upn|code|key|token|text|answer|name)", RegexOptions.IgnoreCase);

    public override void OnEnd(Activity activity)
    {
        foreach (var tag in DropTags) activity.SetTag(tag, null);
        foreach (var (key, _) in activity.TagObjects.ToList())
            if (SensitiveName.IsMatch(key)) activity.SetTag(key, null);
        activity.DisplayName = RouteTemplateOnly(activity);   // "POST /api/surveys/{surveyId}/…", never the concrete URL
    }
}
```

Same idea for logs: an OpenTelemetry log processor that drops attributes matching the sensitive pattern (rules: `%oid%`, `%email%`, `%code%`) and drops `exception.message` / `exception.stacktrace` for exceptions from Npgsql/EF.

### Platform settings (infra, raised separately)

- App Insights: keep default IP masking (don't set `DisableIpMasking`).
- App Service: HTTP logging off, ARR affinity off.
- PostgreSQL: `log_error_verbosity = TERSE` (drops DETAIL lines that contain key values), no `log_statement = all`, `log_parameter_max_length_on_error = 0`.
- No App Insights JS SDK in the portals (frontend; listed for completeness).

---

## 5. Privacy-safe logging

Use source-generated `LoggerMessage` methods with explicit, allowed parameters:

```csharp
internal static partial class ResponsesLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Close failed for round {RoundId} with {ExceptionType}")]
    public static partial void CloseFailed(ILogger logger, Guid roundId, string exceptionType);
}
```

| Allowed | Never |
|---|---|
| Resource ids: survey, round, version, item, topic | Employee `oid`, UPN, email, name, IP |
| Request/command **type** names, error **codes** | Request/response objects, command records (they contain answers/text) |
| Counts that are not per person and not below-threshold results | Response counts for unreleased rounds |
| Exception **type** names | Exception messages/stack traces from DB, crypto or validation (may contain values) |
| Durations, status codes | Participation/owner keys, key versions, ciphertext, plaintext, secrets |
| Job names | Job arguments other than round ids |

Rules:
- `Warning` and above in production; no per-request `Information` logs.
- No `logger.LogError(ex, ...)` with the exception object for database or crypto exceptions; log the type and a fixed message.
- No string interpolation in log messages (`$"..."`); structured parameters only, so analyzers and processors can see them.
- `HR` names appear only in the audit table, not in logs.

---

## 6. EF Core / Npgsql / ASP.NET Core settings

| Setting | Value |
|---|---|
| `EnableSensitiveDataLogging()` | Never (CI greps for it) |
| `EnableDetailedErrors()` | Development only |
| Npgsql connection string `Include Error Detail` | Never `true` |
| EF Core command logging (`Microsoft.EntityFrameworkCore.Database.Command`) | `Warning` (no SQL at Information) |
| `Microsoft.AspNetCore` logging | `Warning` (already in `appsettings.json`) |
| HTTP logging middleware (`AddHttpLogging`) | Not used |
| Developer exception page | Development only |
| `ProblemDetails` | No exception details, no `instance` path (see `crewvoice-dotnet-endpoints`) |

---

## 7. Alerts and health

- `GET /api/health`: anonymous, returns `{ status }` only (exists in `Program.cs`). Add DB connectivity checks with `AddHealthChecks().AddNpgSql(...)` per module role if needed; the response stays a status, no details.
- App Insights alerts (infra): failed requests rate, exceptions, Hangfire job in *Failed* state (logged as `Warning` by a job filter with the job name and round id), Key Vault/Graph dependency failures.
- Dashboards show rates and durations, never per-user data.

---

## 8. Tests (`crewvoice-dotnet-testing`)

- **Audit:** HR command → exactly one `hr_action` row with the right action/target, in the same transaction (force a failure after `Record` → no action row and no audit row). Employee command → no audit row.
- **Audit target validation:** free text or keys rejected.
- **Log capture:** run submit, send feedback, reply, close round (success and failure paths) with a capturing `ILoggerProvider`; assert no synthetic `oid`, email, name, part/owner key (hex/base64), answer or feedback text appears, including in exception output.
- **Telemetry:** an in-memory OpenTelemetry exporter in integration tests; assert scrubbed tags are absent.
- **Static:** grep for `EnableSensitiveDataLogging`, `Include Error Detail`, `LogInformation(` in request paths.
