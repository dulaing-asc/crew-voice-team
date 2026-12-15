# Authentication and Authorization: Complete Reference

Packages: `Microsoft.Identity.Web` (API token validation), `Microsoft.Graph` + `Azure.Identity` (Graph). Pin versions per `.csproj` (D-17). Frontend already uses `@azure/msal-browser` / `@azure/msal-react`.

---

## 1. Entra setup the code expects

Created through Terraform (`azuread` provider) as a separate infra change; listed here so code and infra agree.

| Object | Settings |
|---|---|
| API app registration ("Crew Voice API") | Single tenant; Application ID URI `api://<api-client-id>`; delegated scope `access_as_user`; access token version 2; **app roles** below; "Assignment required" on the enterprise app |
| App roles | `Employee`, `CrewVoice.HR`, `CrewVoice.HRAdmin` (decided, PR #12). HR Admin has everything HR has, plus read-only access to the audit log. IT assigns them; the app never does. |
| Employee portal SPA registration | Redirect URI(s) for the employee host; requests `api://<api-client-id>/access_as_user` |
| HR portal SPA registration | Same scope; HR routes `/api/hr/*`, HR Admin `/api/admin/*` (D-8) |
| App Service Managed Identity | Graph **application** permission for reading users/app role assignments (D-18), admin-consented by Ascentic IT |

Ask IT early: Graph permissions and role assignment need a tenant admin (from the architecture review).

---

## 2. JWT validation (Host / BuildingBlocks)

```csharp
// BuildingBlocks.Api/Authorization/AuthenticationRegistration.cs
public static IServiceCollection AddCrewVoiceAuthentication(this IServiceCollection services, IConfiguration configuration)
{
    services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddMicrosoftIdentityWebApi(jwt =>
        {
            configuration.Bind("AzureAd", jwt);
            jwt.TokenValidationParameters.RoleClaimType = "roles";
            jwt.TokenValidationParameters.NameClaimType = "name";
            jwt.MapInboundClaims = false;                 // keep "oid", "tid", "roles" as-is
            jwt.SaveToken = false;
            jwt.IncludeErrorDetails = false;              // don't leak validation details
        }, identity => configuration.Bind("AzureAd", identity));

    services.AddAuthorizationBuilder()
        .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())   // deny by default
        .AddPolicy(Policies.Employee, p => p.RequireRole(Roles.Employee, Roles.Hr, Roles.HrAdmin))
        .AddPolicy(Policies.Hr, p => p.RequireRole(Roles.Hr, Roles.HrAdmin))   // HR Admin includes HR
        .AddPolicy(Policies.HrAdmin, p => p.RequireRole(Roles.HrAdmin));
    return services;
}
```

```json
"AzureAd": {
  "Instance": "https://login.microsoftonline.com/",
  "TenantId": "<ascentic-tenant-id>",
  "ClientId": "<api-client-id>",
  "Audience": "api://<api-client-id>"
}
```

- Single tenant: validate issuer for Ascentic's tenant only; reject tokens with another `tid`.
- Bearer tokens only; **no cookies** (the API sets none). No auth state in the browser beyond MSAL's.
- Whether an HR user also needs the `Employee` role to answer surveys is not decided; the `Employee` policy above lets HR and HR Admin call employee endpoints. HR Admin passes the `Hr` policy (decided, PR #12) and is the only role that passes `HrAdmin`, which guards `/api/admin/*` (the audit log, read-only).

```csharp
// BuildingBlocks.Api/Authorization/Roles.cs: the ONLY place role values appear
public static class Roles
{
    public const string Employee = "Employee";
    public const string Hr = "CrewVoice.HR";
    public const string HrAdmin = "CrewVoice.HRAdmin";
}

public static class Policies
{
    public const string Employee = "crewvoice.employee";
    public const string Hr = "crewvoice.hr";
    public const string HrAdmin = "crewvoice.hradmin";
}
```

The role values are decided (PR #12) and defined only in `Roles`. Everything else references the constants, never the strings.

---

## 3. Policies on endpoints

```csharp
var hr = app.MapGroup("/api/hr/surveys").RequireAuthorization(Policies.Hr);
var admin = app.MapGroup("/api/admin").RequireAuthorization(Policies.HrAdmin);   // audit log, read-only
var employee = app.MapGroup("/api/feedback").RequireAuthorization(Policies.Employee);
app.MapGet("/api/health", ...).AllowAnonymous();
```

- Every group sets a policy explicitly, even though the fallback denies anonymous calls.
- Resource checks (ownership, round state, thresholds) belong in handlers, not in policies.
- Tests: no token → 401; employee token on an HR route → 403; every mapped endpoint has authorization metadata.

---

## 4. `ICurrentUser` (Identity.Contracts)

```csharp
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    bool IsInRole(string role);
    HrActor HrActor { get; }   // HR or HR Admin only; throws InvalidOperationException otherwise
}
public sealed record HrActor(Guid HrOid, string DisplayName);
```

Implementation (Identity.Infrastructure): reads `HttpContext.User`.

```csharp
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser, ICurrentUserIdentity, IHrActorAccessor
{
    private ClaimsPrincipal User => accessor.HttpContext?.User ?? new ClaimsPrincipal();

    public bool IsAuthenticated => User.Identity?.IsAuthenticated == true;
    public bool IsInRole(string role) => User.IsInRole(role);

    public HrActor HrActor => IsInRole(Roles.Hr) || IsInRole(Roles.HrAdmin)
        ? new HrActor(ReadOid(), User.FindFirstValue("name") ?? "HR")
        : throw new InvalidOperationException("Caller is not HR.");

    // BuildingBlocks.Application.Audit.IHrActorAccessor: lets AuditLog get the HR actor without referencing Identity.
    (Guid HrOid, string DisplayName) IHrActorAccessor.GetHrActor() { var a = HrActor; return (a.HrOid, a.DisplayName); }

    // Identity-internal only (ICurrentUserIdentity is internal): used by the HMAC key providers.
    public Guid RequireEmployeeOid() => IsAuthenticated ? ReadOid() : throw new InvalidOperationException("Not signed in.");

    private Guid ReadOid() => Guid.Parse(User.FindFirstValue("oid") ?? throw new InvalidOperationException("Token has no oid."));
}
```

- `ICurrentUserIdentity` is `internal` to Identity: no other module can get an employee `oid` (architecture test).
- Register the one scoped `HttpCurrentUser` under all three interfaces (`ICurrentUser`, `ICurrentUserIdentity`, `IHrActorAccessor`). `IHrActorAccessor` returns only the **HR** actor; see `crewvoice-dotnet-audit-observability`.
- Role checks are synchronous claim reads (no I/O); async is reserved for database, Key Vault and Graph calls.
- Jobs run without a user: `ICurrentUser.IsAuthenticated` is false; never fake one.

---

## 5. `/api/me`

```csharp
employee.MapGet("/api/me", (ICurrentUser user, ClaimsPrincipal principal) =>
    TypedResults.Ok(new MeResponse(
        DisplayName: principal.FindFirstValue("name") ?? "",
        IsHr: user.IsInRole(Roles.Hr) || user.IsInRole(Roles.HrAdmin))))
    .WithSummary("Who am I (for the portal)");

public sealed record MeResponse(string DisplayName, bool IsHr);
```

Returns the caller's own display name from the token (not stored) and flags for the UI. Never the `oid`, email or keys.

---

## 6. Microsoft Graph

```csharp
// Identity.Infrastructure/Directory/GraphRegistration.cs
services.AddSingleton(sp =>
{
    var credential = sp.GetRequiredService<TokenCredential>();    // Managed Identity in Azure
    return new GraphServiceClient(credential, ["https://graph.microsoft.com/.default"]);
});
services.AddScoped<IEmployeeDirectory, GraphEmployeeDirectory>();
```

```csharp
internal sealed class GraphEmployeeDirectory(GraphServiceClient graph, IOptions<EntraOptions> options) : IEmployeeDirectory
{
    // D-18 default: users assigned the Employee app role on the API's enterprise app.
    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        var count = 0;
        var page = await graph.ServicePrincipals[options.Value.ApiServicePrincipalId].AppRoleAssignedTo
            .GetAsync(r => r.QueryParameters.Top = 999, ct);
        while (page is not null)
        {
            count += page.Value?.Count(a => a.AppRoleId == options.Value.EmployeeAppRoleId
                                         && a.PrincipalType == "User") ?? 0;
            if (page.OdataNextLink is null) break;
            page = await graph.ServicePrincipals[options.Value.ApiServicePrincipalId].AppRoleAssignedTo
                .WithUrl(page.OdataNextLink).GetAsync(cancellationToken: ct);
        }
        return count;
    }
}
```

- If eligibility is decided differently (all member users, a group), only this class changes; with group assignments, expand group members.
- The count is taken when a round opens and stored as `round.eligible_employee_count`; Graph is not called per request.
- The employee **list** is used only by the reminder service (after the MVP, D-4), in memory, inside Identity; never returned to another module.
- Handle `ServiceException` 429/5xx with retries (Graph SDK has retry middleware); never log user ids from Graph responses.

---

## 7. Local development and tests

- Local: a dev app registration in a test tenant, or the test auth handler below behind `IsDevelopment()`. Use `backend/src/Host/Host.http` with a token from `az account get-access-token --resource api://<api-client-id>` (developer's own account; synthetic data only).
- Integration tests: a `TestAuthHandler` scheme registered by `WebApplicationFactory` that builds a principal from headers (`X-Test-Oid`, `X-Test-Roles`) with **synthetic** GUIDs. It must never be registered outside tests.

```csharp
public sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> o, ILoggerFactory l, UrlEncoder e)
    : AuthenticationHandler<AuthenticationSchemeOptions>(o, l, e)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Test-Oid", out var oid)) return Task.FromResult(AuthenticateResult.NoResult());
        var claims = new List<Claim> { new("oid", oid!), new("name", "Test User") };
        claims.AddRange(Request.Headers["X-Test-Roles"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(r => new Claim("roles", r)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test", "name", "roles"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, "Test")));
    }
}
```

- Graph in tests: a fake `IEmployeeDirectory` returning a fixed count.

---

## 8. Don'ts

- Don't read `oid`, `upn`, `email` or `preferred_username` claims outside Identity.
- Don't log tokens, claims, `User.Identity.Name` or Graph user objects.
- Don't put user ids in URLs, query strings or telemetry (`enduser.id` is scrubbed, but don't set it).
- Don't assign app roles from the app; IT does it in Entra.
- Don't let HR call `/api/admin/*`: HR Admin is a separate role.
- Don't accept ID tokens or tokens for other audiences; don't disable issuer/audience validation in non-test code.
- Don't set cookies or enable ARR affinity.
