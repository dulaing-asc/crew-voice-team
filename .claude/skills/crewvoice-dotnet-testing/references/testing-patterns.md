# Testing Patterns

Applies `.claude/rules/testing.md` to the diagram design. Section numbers are cited from other skills: create-module cites §4, module-contracts cites §5, anonymity cites §6.

---

## 1. Conventions

| Rule | Detail |
|---|---|
| Framework | xUnit 2.9.3 (already in all three projects). Arrange / Act / Assert. |
| Naming | `Method_Scenario_Expected`, e.g. `Submit_SecondAnswerSameRound_ReturnsConflict` |
| Acceptance criteria | `[Trait("AC", "NNN-ACn")]`; the id must exist in an **Approved** spec in `docs/specs/` |
| Privacy tests | also `[Trait("Category", "Privacy")]` so CI can report them separately |
| Determinism | `FakeClock` (date-only) and `SeededShuffler` / `SequentialIdGenerator`; never `DateTime.UtcNow`, `Random.Shared` or `Guid.NewGuid()` in a test |
| Data | Synthetic only: `"Answer text A"`, `Guid` constants, made-up oids. No real names, answers or thread text. |
| Output | Never print test content, keys, tokens or connection strings to the CI log (`ITestOutputHelper` only for counts and statuses) |
| Placeholders | Delete `UnitTest1.cs` in a project when its first real test lands |

### Shared fakes (put in a `TestSupport` folder per test project)

```csharp
public sealed class FakeClock(DateOnly today) : IClock
{
    public DateOnly Today { get; private set; } = today;
    public void Advance(int days) => Today = Today.AddDays(days);
}

public sealed class SequentialIdGenerator : IIdGenerator
{
    private int _next;
    public Guid NewId() => new($"00000000-0000-4000-8000-{++_next:D12}");   // valid v4 shape
}

public sealed class SeededShuffler(int seed) : IShuffler
{
    public void Shuffle<T>(IList<T> items)
    {
        var rng = new Random(seed);                    // test only: production uses the crypto shuffler
        for (var i = items.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }
}
```

Crypto in tests: use the real `EnvelopeCipher` and `Hmac` with **local test keys** (an in-memory `IKeyWrapper` (`LocalKeyWrapper`) and `ISecretRing` (`StaticSecretRing`) with fixed test keys, as `crewvoice-dotnet-cryptography` §8 describes). Never call Key Vault from tests.

---

## 2. Unit tests (`backend/tests/UnitTests`)

No database, no network. Test domain rules and handlers with fakes.

```csharp
public class RoundTests
{
    [Fact]
    [Trait("AC", "002-AC4")]
    public void BeginClosing_WhenOpen_MovesToClosing()
    {
        var round = Round.Create(Ids.Round1, Ids.Survey1, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 16));
        round.Open();

        var result = round.BeginClosing();

        Assert.True(result.IsSuccess);
        Assert.Equal(RoundStatus.Closing, round.Status);
    }

    [Fact]
    public void BeginClosing_WhenDraft_ReturnsInvalidTransition()
    {
        var round = Round.Create(Ids.Round1, Ids.Survey1, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 16));

        var result = round.BeginClosing();

        Assert.Equal(RoundErrors.InvalidTransition, result.Error);
    }
}
```

Handler tests use hand-written fakes for Contracts interfaces (`FakeSurveyCatalog`, `FakeParticipationKeyProvider`). Don't mock EF; anything that needs SQL semantics (unique index, advisory lock, transaction) belongs in integration tests.

```csharp
[Fact]
public async Task Handle_RoundNotOpen_ReturnsRoundClosedAndStoresNothing()
{
    var store = new RecordingSubmissionStore();
    var handler = new SubmitResponseCommandHandler(
        new FakeSurveyCatalog(openRound: null), new FakeParticipationKeyProvider(), store, TestCipher.Responses());

    var result = await handler.Handle(new SubmitResponseCommand(Ids.Round1, SyntheticAnswers.Two), default);

    Assert.Equal(ResponseErrors.RoundNotOpen, result.Error);
    Assert.Empty(store.Calls);
}
```

---

## 3. Integration tests (`backend/tests/IntegrationTests`)

### Database

- Real PostgreSQL 17, built by `infrastructure/docker/postgres/init/01-modules.sh` so the five schemas (`surveys`, `responses`, `feedback`, `audit`, `hangfire`) and their `<schema>_owner` and `<schema>_app` logins exist. Identity has none.
- Runner: **Testcontainers** (decided, PR #12). It never touches local data. It needs `Testcontainers.PostgreSql` added to `IntegrationTests.csproj`.
- Connect as the module's `_app` login. Use `<module>_owner` only to run the migration bundle (as the deploy pipeline does) and `crewvoice_admin` (the container superuser) only in fixture setup.
- Never wipe a shared database. With Testcontainers each run gets a fresh container; reset between tests with `TRUNCATE` run as the module role on its own tables.

```csharp
public sealed class PostgresFixture : IAsyncLifetime
{
    private const string TestPassword = "test-only-pw";      // synthetic, container-local

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder()
        .WithImage("postgres:17")
        .WithDatabase("crewvoice")
        .WithEnvironment("SURVEYS_OWNER_DB_PASSWORD", TestPassword).WithEnvironment("SURVEYS_APP_DB_PASSWORD", TestPassword)
        .WithEnvironment("RESPONSES_OWNER_DB_PASSWORD", TestPassword).WithEnvironment("RESPONSES_APP_DB_PASSWORD", TestPassword)
        .WithEnvironment("FEEDBACK_OWNER_DB_PASSWORD", TestPassword).WithEnvironment("FEEDBACK_APP_DB_PASSWORD", TestPassword)
        .WithEnvironment("AUDIT_OWNER_DB_PASSWORD", TestPassword).WithEnvironment("AUDIT_APP_DB_PASSWORD", TestPassword)
        .WithEnvironment("HANGFIRE_OWNER_DB_PASSWORD", TestPassword).WithEnvironment("HANGFIRE_APP_DB_PASSWORD", TestPassword)
        .WithResourceMapping(
            new FileInfo(RepoPaths.InitScript),                 // infrastructure/docker/postgres/init/01-modules.sh
            "/docker-entrypoint-initdb.d/")
        .Build();

    public string AdminConnectionString => _db.GetConnectionString();   // setup only

    public string ConnectionStringFor(string module) =>
        new NpgsqlConnectionStringBuilder(_db.GetConnectionString())
        { Username = $"{module}_app", Password = TestPassword }.ConnectionString;

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        await MigrationRunner.ApplyAllAsync(this);               // each module's migrations, as its own role (D-13)
    }

    public Task DisposeAsync() => _db.DisposeAsync().AsTask();
}
```

### Host

```csharp
public sealed class CrewVoiceApiFactory(PostgresFixture db) : WebApplicationFactory<Program>
{
    public InMemoryLogSink Logs { get; } = new();
    public ActivityCollector Activities { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Surveys", db.ConnectionStringFor("surveys"));
        builder.UseSetting("ConnectionStrings:Responses", db.ConnectionStringFor("responses"));
        builder.UseSetting("ConnectionStrings:Feedback", db.ConnectionStringFor("feedback"));
        builder.UseSetting("Anonymity:MinimumGroupSize", "7");
        builder.UseSetting("Hangfire:Enabled", "false");        // jobs are invoked directly in tests (§8)

        builder.ConfigureTestServices(services =>
        {
            services.AddTestAuthentication();                    // TestAuthHandler, see crewvoice-dotnet-authentication
            services.AddSingleton<IKeyWrapper, LocalKeyWrapper>();          // fixed test keys, never Key Vault
            services.AddSingleton<ISecretRing, StaticSecretRing>();
            services.AddSingleton<IEmployeeDirectory>(new FakeEmployeeDirectory(count: 40));
            services.AddSingleton<IClock>(new FakeClock(new DateOnly(2026, 11, 2)));
            services.AddSingleton<IShuffler>(new SeededShuffler(seed: 42));
            services.AddLogging(l => l.AddProvider(Logs));
            services.AddSingleton(Activities);
        });
    }

    public HttpClient ClientAs(TestUser user) { /* sets X-Test-Oid (synthetic GUID) and X-Test-Roles, read by TestAuthHandler */ }
}
```

`TestUser` presets: `TestUser.Employee("e1")`, `TestUser.Employee("e2")`, `TestUser.Hr("h1")`, `TestUser.Anonymous`. The string is turned into a synthetic oid; tests never use real ones.

---

## 4. Architecture tests (`backend/tests/ArchitectureTests`)

NetArchTest.Rules 1.3.2. Load assemblies through a marker type per project (`<Module>.Domain.AssemblyReference`, etc.). Add the rule test in the same PR that adds or changes a rule in `.claude/rules/backend-modules.md`.

```csharp
public class ModuleBoundaryTests
{
    public static TheoryData<string> Modules => new() { "Identity", "Surveys", "Responses", "Feedback" };
    // Keep this list in step with src/Modules (ModuleList_ComparedWithSourceFolders_Matches checks it).

    [Theory, MemberData(nameof(Modules))]
    public void Module_DoesNotReferenceOtherModulesExceptContracts(string module)
    {
        var others = Modules.Select(m => (string)m[0]).Where(m => m != module);
        var forbidden = others.SelectMany(o => new[]
            { $"{o}.Api", $"{o}.Application", $"{o}.Domain", $"{o}.Infrastructure" }).ToArray();

        var result = Types.InAssemblies(ModuleAssemblies.Of(module))
            .ShouldNot().HaveDependencyOnAny(forbidden)
            .GetResult();

        Assert.True(result.IsSuccessful, Failing(result));
    }

    [Theory, MemberData(nameof(Modules))]
    public void Contracts_DependsOnNothingButBcl(string module)
    {
        var result = Types.InAssembly(ModuleAssemblies.Contracts(module))
            .ShouldNot().HaveDependencyOnAny(
                "BuildingBlocks", "Microsoft.EntityFrameworkCore", "MediatR", "Microsoft.AspNetCore",
                $"{module}.Application", $"{module}.Domain", $"{module}.Infrastructure", $"{module}.Api")
            .GetResult();

        Assert.True(result.IsSuccessful, Failing(result));
    }

    [Theory, MemberData(nameof(Modules))]
    public void Domain_DependsOnlyOnPrimitives(string module)
    {
        var result = Types.InAssembly(ModuleAssemblies.Domain(module))
            .ShouldNot().HaveDependencyOnAny(
                "Microsoft.EntityFrameworkCore", "BuildingBlocks.Application", "BuildingBlocks.Infrastructure",
                "BuildingBlocks.Api", "MediatR", "Npgsql")
            .GetResult();

        Assert.True(result.IsSuccessful, Failing(result));
    }

    [Theory, MemberData(nameof(Modules))]
    public void Application_DoesNotDependOnInfrastructureOrApi(string module) { /* same shape */ }

    [Fact]
    public void BuildingBlocks_DoesNotReferenceAnyModule() { /* no dependency on any "<Module>." namespace */ }

    [Fact]
    public void HostJobs_DependOnlyOnContracts()
    {
        var result = Types.InAssembly(typeof(Program).Assembly)
            .That().ResideInNamespace("Host.Jobs")
            .ShouldNot().HaveDependencyOnAny(Modules.SelectMany(NonContractsLayers).ToArray())
            .GetResult();

        Assert.True(result.IsSuccessful, Failing(result));
    }

    [Fact]
    public void Solution_UsesNoMessageBroker()
    {
        var result = Types.InAssemblies(AllAssemblies.Load())
            .ShouldNot().HaveDependencyOnAny("MassTransit", "RabbitMQ", "Azure.Messaging.ServiceBus")
            .GetResult();

        Assert.True(result.IsSuccessful, Failing(result));
    }

    [Fact]
    public void CurrentUserIdentity_IsInternalToIdentity()
    {
        var type = ModuleAssemblies.Infrastructure("Identity").GetTypes()
            .Single(t => t.Name == "ICurrentUserIdentity");
        Assert.False(type.IsPublic);
    }

    [Fact]
    public void KeyTypes_AreNotUsedInApiLayers()
    {
        var result = Types.InAssemblies(Modules.Select(m => ModuleAssemblies.Api((string)m[0])))
            .ShouldNot().HaveDependencyOnAny("Identity.Contracts.ParticipationKey", "Identity.Contracts.OwnerKey")
            .GetResult();

        Assert.True(result.IsSuccessful, Failing(result));
    }

    private static string Failing(TestResult r) => string.Join(", ", r.FailingTypeNames ?? []);
}
```

Also add these entity rules here:

- Every type implementing `IAnonymousEntity` has no `DateTime`/`DateTimeOffset` property and does not implement `IAuditable`.
- No type in `Surveys.*`, `Responses.*` or `Feedback.*` has a property named like `*Oid*`, `*Email*` or `*UserId*`. The exception is `Feedback` HR fields named `*HrOid*`.

---

## 5. Contracts privacy test

A reflection test over every `*.Contracts` assembly. It fails if any method's parameters plus return type (unwrapping `Task<>`, `Result<>`, collections and record properties, recursively) carry **both** an identity type and a content type. It also fails if any Contracts method returns a raw oid.

```csharp
public class ContractsPrivacyTests
{
    private static readonly Type[] IdentityTypes = [typeof(ParticipationKey), typeof(OwnerKey)];
    private static readonly string[] IdentityNames = ["oid", "objectid", "userid", "email", "upn"];
    private static readonly string[] ContentNames = ["answer", "answers", "content", "text", "body", "message", "ciphertext"];

    public static TheoryData<MethodInfo> ContractMethods() { /* all public interface methods in *.Contracts */ }

    [Theory, MemberData(nameof(ContractMethods))]
    [Trait("Category", "Privacy")]
    public void ContractMethod_NeverCarriesIdentityAndContent(MethodInfo method)
    {
        var shape = ContractShape.Of(method);       // flattened parameter + return members (name, type)

        var hasIdentity = shape.Any(m => IdentityTypes.Contains(m.Type) || IdentityNames.Any(n => m.Name.Contains(n, StringComparison.OrdinalIgnoreCase)));
        var hasContent = shape.Any(m => ContentNames.Any(n => m.Name.Contains(n, StringComparison.OrdinalIgnoreCase)));

        Assert.False(hasIdentity && hasContent, $"{method.DeclaringType!.Name}.{method.Name}");
    }

    [Theory, MemberData(nameof(ContractMethods))]
    [Trait("Category", "Privacy")]
    public void ContractMethod_NeverReturnsRawOid(MethodInfo method)
    {
        var returned = ContractShape.OfReturn(method);
        Assert.DoesNotContain(returned, m => m.Name.Contains("oid", StringComparison.OrdinalIgnoreCase)
                                          && !m.Name.Contains("HrOid", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Category", "Privacy")]
    public void KeyTypes_RedactToStringAndRefuseSerialization()
    {
        var key = new ParticipationKey(new byte[32], keyVersion: 1);
        Assert.Equal("ParticipationKey([redacted])", key.ToString());
        Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(key));
    }
}
```

Name-based checks are a safety net, not proof. Review every Contracts change by hand as well (`privacy-review` label).

---

## 6. Anonymity / privacy tests

Integration tests, all tagged `[Trait("Category", "Privacy")]`. Each row is required once the area it covers exists.

| Area | Test | Asserts |
|---|---|---|
| Schema | `Schema_NonUsersSchemas_HaveNoEmployeeIdentityColumns` | `information_schema.columns` in `surveys`, `responses`, `feedback` has no column matching `%oid%`, `%email%`, `%user%`, except `audit.hr_action.hr_oid` |
| Schema | `Schema_AnonymousTables_HaveNoTimestampColumns` | `responses.participation`, `responses.response_staging`, `responses.round_result*`, `feedback.item`, `feedback.owner_index` have no `timestamp`/`timestamptz` columns; only `date` |
| Schema | `Schema_NoCrossSchemaForeignKeys` | no FK in `information_schema.table_constraints` whose referenced table is in another schema |
| Roles | `Role_EachModuleRole_IsDeniedOtherSchemas` | for every role × other schema, `SELECT` (and `INSERT`) fails with 42501 `insufficient_privilege` |
| Submit | `Submit_StoresParticipationAndStagingAtomically` | after submit: exactly one participation row and N staging rows; force a failure after the participation insert (a failing interceptor) → neither exists |
| Submit | `Submit_SecondAnswerSameRound_Returns409` | second submit by the same `TestUser` in the same round → 409, no extra rows |
| Submit | `Submit_SameEmployeeNextRound_Succeeds` | duplicate prevention is per round, not per survey |
| Submit | `Submit_Concurrent_OnlyOneSucceeds` | 10 parallel submits by the same user → one 204, the rest 409 |
| Submit | `Submit_StagingRows_CarryNoKeyAndNoTime` | `response_staging` columns are only id, round_id, ciphertext, key_version |
| Submit | `Submit_DuplicateError_DoesNotLeakKey` | the 409 body and captured logs contain no part_key bytes (hex or base64) and no Npgsql DETAIL text |
| Close | `CloseRound_ShufflesAndReidentifies` | with `SeededShuffler(42)`, result row order ≠ staging insert order; result ids ∉ staging ids |
| Close | `CloseRound_DeletesParticipationAndStaging` | after close: zero rows in both tables for the round |
| Close | `CloseRound_RunTwice_IsIdempotent` | second run is a no-op; one `round_result` |
| Close | `CloseRound_SubmitDuringClose_IsRejected` | a submit racing the close (advisory lock held by the test) gets 409 `RoundNotOpen`; nothing lands after the shuffle |
| Results | `Results_BelowThreshold_AreSuppressed` | n = threshold − 1 → suppressed response, no counts |
| Results | `Results_OverlappingCohorts_CannotIsolate` | two filters whose difference is below the threshold → the smaller cohort is suppressed (differencing) |
| Results | `Results_ThresholdComesFromConfig` | changing `Anonymity:MinimumGroupSize` changes the outcome |
| Ownership | `Feedback_OtherEmployeesItem_Returns404` | `e2` requesting `e1`'s item id → 404 (not 403) |
| Ownership | `Feedback_HrList_ShowsNoAuthor` | HR view responses contain no author field and no owner key |
| Ownership | `Feedback_HrOpen_SetsSeenNotRead` | opening sets `hr_opened_on` only; `hr_unread` follows replies |
| Bodies | `Responses_NeverEchoContentOrKeys` | scan every response body in the privacy suite: no answer/message text, no key bytes, no oid |
| Bodies | `Api_SetsNoCookies` | no `Set-Cookie` header on any endpoint |
| Logs | `Logs_NormalAndErrorPaths_HaveNoIdentifiersOrContent` | `InMemoryLogSink` and `ActivityCollector` contain no synthetic oid, email, answer text, message text or key bytes; also after a forced exception |
| Audit | `Audit_HrAction_SavedInSameTransaction` | HR action + audit row commit together; a rollback leaves neither. The row is plain SQL on the module's connection (OD-3); the table does not exist until OD-5 is settled, so create it as `audit_owner` in test setup |
| Code | `Code_NeverUsesEnableSensitiveDataLogging` | grep of `backend/src` finds no `EnableSensitiveDataLogging` (same check as CI) |

Helpers:

```csharp
public static class LeakAssert
{
    public static void NoSecrets(string haystack, params string[] secrets)
    {
        foreach (var s in secrets)
            Assert.DoesNotContain(s, haystack, StringComparison.OrdinalIgnoreCase);   // message names no secret
    }

    public static string[] Forms(byte[] key) =>
        [Convert.ToHexString(key), Convert.ToBase64String(key), Convert.ToBase64String(key).TrimEnd('=')];
}
```

`Assert.DoesNotContain` prints the haystack on failure. For log captures, assert `Assert.False(haystack.Contains(s))` with a fixed message, so a failure doesn't print the leaked content to CI.

There is no anonymous endpoint group (C-3), so no `Authorization`-header test. Instead test access control: 401 without a token, 403 for an Employee on `/api/hr/*` and `/api/admin/*`, 403 for HR on `/api/admin/*`.

---

## 7. API tests

Per endpoint, in `IntegrationTests`:

- Happy path status and shape (`TypedResults`).
- 401 without a user; 403 with the wrong role (`Policies.Hr` vs `Policies.Employee`).
- 400 validation returns ProblemDetails **without echoing the input** (assert that the submitted synthetic text is absent).
- 404 for another employee's resource (ownership), never 403.

```csharp
[Fact]
[Trait("AC", "003-AC1")]
public async Task PostResponse_ValidAnswers_Returns204()
{
    var client = _factory.ClientAs(TestUser.Employee("e1"));
    await Seed.OpenRoundAsync(_factory, Ids.Round1);

    var res = await client.PostAsJsonAsync($"/api/surveys/{Ids.Survey1}/rounds/{Ids.Round1}/responses", SyntheticAnswers.TwoRequest);

    Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
}

[Fact]
public async Task PostResponse_InvalidAnswer_ProblemDoesNotEchoInput()
{
    var client = _factory.ClientAs(TestUser.Employee("e1"));
    var res = await client.PostAsJsonAsync($"/api/surveys/{Ids.Survey1}/rounds/{Ids.Round1}/responses", SyntheticAnswers.TooLong("Synthetic marker 7f3a"));

    Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    Assert.False((await res.Content.ReadAsStringAsync()).Contains("Synthetic marker 7f3a"));
}
```

---

## 8. Job tests

Hangfire is disabled in the `Testing` environment. Resolve the job class from the factory's services and call `RunAsync` directly, with `FakeClock` and `SeededShuffler`. Register a `RecordingBackgroundJobClient` (a fake `IBackgroundJobClient` that stores the `Job` passed to `Create`) so `CloseDueRoundsJob` can enqueue without a Hangfire server; the test then runs the recorded `CloseRoundJob` itself.

- `CloseDueRoundsJob_EnqueuesOnlyRoundsPastEndDate`: advance the fake clock; the recording client holds one job per due round.
- `CloseRoundJob_FailsMidway_RetryCompletes`: inject a failure after Surveys→Closing; the rerun finishes and the result is correct.
- `CloseRoundJob_Arguments_CarryOnlyRoundId`: the recorded `Job.Args` hold a `Guid` round id and a `CancellationToken`, nothing else.
- `ScrubExceptionStateFilter_RemovesExceptionMessage`: the stored failed state has the exception type but no message.

---

## 9. CI

`.github/workflows/pr-checks.yml` runs `dotnet build` and `dotnet test` on `backend/CrewVoice.slnx`. Integration tests need Docker on the runner (ubuntu-latest has it). Suggested additions; they change CI, so propose them, don't apply them unasked:

- Report the privacy suite separately: `dotnet test --filter "Category=Privacy"`.
- Keep the `EnableSensitiveDataLogging` grep step even though §6 has a test for it.
- Use `--logger "trx"` without console verbosity so test content never reaches the log.

The Playwright end-to-end privacy test (anonymous flow, then a telemetry scan) belongs to the frontend. It is out of scope for this backend skill.
