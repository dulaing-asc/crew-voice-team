# Post-Generation Wiring Steps

After generating the module files, show the user these exact steps. Offer to make the edits and run the commands; don't edit `Program.cs`, `.csproj` files or infrastructure unless the user agrees.

All commands run from the repo root.

---

## 1. Add projects to the solution (`.slnx`)

```bash
dotnet sln backend/CrewVoice.slnx add --solution-folder src/Modules/{ModuleName} \
  backend/src/Modules/{ModuleName}/{ModuleName}.Contracts/{ModuleName}.Contracts.csproj \
  backend/src/Modules/{ModuleName}/{ModuleName}.Domain/{ModuleName}.Domain.csproj \
  backend/src/Modules/{ModuleName}/{ModuleName}.Application/{ModuleName}.Application.csproj \
  backend/src/Modules/{ModuleName}/{ModuleName}.Infrastructure/{ModuleName}.Infrastructure.csproj \
  backend/src/Modules/{ModuleName}/{ModuleName}.Api/{ModuleName}.Api.csproj
```

Check `backend/CrewVoice.slnx` afterwards: the new projects should sit in a `/src/Modules/{ModuleName}/` folder like the existing modules.

**Renaming a module (as `Users` → `Identity` was done):** use `git mv` per project, rename the `.csproj` files, update namespaces, the `.slnx` paths and `Host.csproj` references in one commit. Copy-and-delete if an editor locks the folder.

---

## 2. Reference the module from the Host

`backend/src/Host/Host.csproj` (same pattern as the existing modules):

```xml
<ProjectReference Include="..\Modules\{ModuleName}\{ModuleName}.Api\{ModuleName}.Api.csproj" />
<ProjectReference Include="..\Modules\{ModuleName}\{ModuleName}.Infrastructure\{ModuleName}.Infrastructure.csproj" />
```

If another module will call this one, add a reference from the **caller's** Application (or Infrastructure) project to `{ModuleName}.Contracts` only.

---

## 3. Update `Program.cs`

```csharp
using {ModuleName}.Infrastructure.Extensions;

builder.Services.Add{ModuleName}Module(builder.Configuration);
```

There is no consumer registration, broker configuration or outbox to wire.

Migrations do **not** run at app startup (decided, PR #12). Build the module's migration bundle and run it as the module's owner login, in the deploy pipeline and locally:

```bash
dotnet ef migrations bundle --project src/Modules/{ModuleName}/{ModuleName}.Infrastructure \
  --startup-project src/Host --context {ModuleName}DbContext -o artifacts/{module_lower}-bundle
./artifacts/{module_lower}-bundle --connection "<{module_lower}_owner connection string>"
```

The app itself connects as `{module_lower}_app` (data access only). Never put the owner connection string in app configuration.

---

## 4. Map endpoints

`backend/src/Host/Extensions/WebApplicationExtensions.cs` (create it if it doesn't exist yet):

```csharp
using {ModuleName}.Api;

internal static class WebApplicationExtensions
{
    internal static WebApplication MapEndpoints(this WebApplication app)
    {
        // ... existing modules ...
        app.Map{ModuleName}Endpoints();
        return app;
    }
}
```

---

## 5. Configuration and secrets

`appsettings.json` gets a placeholder only; real values come from user secrets locally and Key Vault in Azure:

```json
"ConnectionStrings": {
  "{ModuleName}": ""
}
```

The developer sets it locally (the password comes from their own `.env`; never read or print `.env`):

```bash
dotnet user-secrets set "ConnectionStrings:{ModuleName}" "Host=127.0.0.1;Port=5432;Database=crewvoice;Username={module_lower}_app;Password=<from your .env>" --project backend/src/Host
```

- Use the module's own role (`{module_lower}_app`), never `crewvoice_admin`.
- Never add `Include Error Detail=true` to any connection string: PostgreSQL error details contain key values.

---

## 6. Database schema and role (persisted modules)

Local dev: `infrastructure/docker/postgres/init/01-modules.sh` creates the `surveys`, `responses`, `feedback`, `audit` and `hangfire` schemas, each with a `<schema>_owner` login (migrations) and a `<schema>_app` login (runtime), and default privileges so the app login can use what the owner creates. A module with a new name needs that script changed (plus `{MODULE}_OWNER_DB_PASSWORD` and `{MODULE}_APP_DB_PASSWORD` entries in `docker-compose.yml` and `.env.example`). Raise that as an `infra` change; this skill doesn't edit infrastructure. The init script runs only when the data volume is first created, so developers must recreate it (`docker compose down -v` wipes local data; the user runs it, not Claude).

Azure: the same schema and login pair is needed; how the logins authenticate is D-11.

---

## 7. Create the initial EF migration

```bash
dotnet ef migrations add Initial_{ModuleName} \
  --project backend/src/Modules/{ModuleName}/{ModuleName}.Infrastructure \
  --startup-project backend/src/Modules/{ModuleName}/{ModuleName}.Infrastructure \
  --context {ModuleName}DbContext \
  --output-dir Persistence/Migrations
```

Review the generated migration: anonymous tables must have **no** timestamp or identity columns.

---

## 8. Add the module to the architecture tests

In `backend/tests/ArchitectureTests`, add the new assemblies to the module list so boundary and privacy rules cover them (`crewvoice-dotnet-testing` §4). Reference the module's projects from `ArchitectureTests.csproj`.

---

## 9. Verify

```bash
dotnet build backend/CrewVoice.slnx
dotnet test backend/CrewVoice.slnx
```

---

## Notes

- Reference modules: **Surveys** (HR-managed configuration, `IAuditable`), **Responses** (anonymous, atomic submit, close-round), **Feedback** (feedback: anonymous, owner index), **Identity** (stateless).
- Infrastructure needs for the new module (Key Vault keys, DB role, Terraform outputs) are listed for the user to raise; `infrastructure/` is not edited by this skill.
