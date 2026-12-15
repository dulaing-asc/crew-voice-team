# Module File Templates

Templates for the five projects. Replace placeholders:
- `{ModuleName}`: PascalCase module name (e.g. `Conversations`)
- `{EntityName}`: PascalCase aggregate name (e.g. `FeedbackItem`)
- `{module_lower}`: lowercase: schema, role prefix and route (e.g. `conversations`)
- `{entity_snake}`: snake_case table name (e.g. `feedback_item`)

Paths are relative to `backend/src/Modules/{ModuleName}/`.

Package versions: the repo pins versions in each `.csproj` (no `Directory.Packages.props`, see D-17). Use the version already used elsewhere in `backend/`; for a first use, pick the latest stable release that supports `net11.0` and use the same version everywhere.

---

## 1. Contracts project

Only create interfaces another module actually needs. Contracts reference **nothing**.

### `{ModuleName}.Contracts/{ModuleName}.Contracts.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>

</Project>
```

### `{ModuleName}.Contracts/I{EntityName}Lookup.cs` (example)
```csharp
namespace {ModuleName}.Contracts;

/// <summary>
/// Called by other modules in-process. Never takes or returns both an employee identity and content,
/// and never returns a raw Entra oid.
/// </summary>
public interface I{EntityName}Lookup
{
    Task<{EntityName}Summary?> GetAsync(Guid id, CancellationToken cancellationToken = default);
}

public sealed record {EntityName}Summary(Guid Id, string Name);
```

---

## 2. Domain project

### `{ModuleName}.Domain/{ModuleName}.Domain.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk">

  <ItemGroup>
    <!-- Tiny primitives project only, never all of BuildingBlocks (backend-modules.md). Proposed; create it with the first entity. -->
    <ProjectReference Include="..\..\..\BuildingBlocks.Primitives\BuildingBlocks.Primitives.csproj" />
  </ItemGroup>

  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>

</Project>
```

### `{ModuleName}.Domain/{EntityName}s/{EntityName}.cs` — HR-managed configuration (Surveys)
```csharp
using BuildingBlocks.Primitives;
using BuildingBlocks.Primitives.Results;

namespace {ModuleName}.Domain.{EntityName}s;

public sealed class {EntityName} : Entity<Guid>, IAuditable   // IAuditable: opt-in CreatedOn/UpdatedOn
{
    private {EntityName}() { }   // EF Core

    private {EntityName}(Guid id, string name) : base(id) => Name = name;

    public string Name { get; private set; } = string.Empty;
    public DateTimeOffset CreatedOn { get; private set; }   // set by BaseDbContext because of IAuditable
    public DateTimeOffset UpdatedOn { get; private set; }

    public static Result<{EntityName}> Create(Guid id, string name)   // id from the BuildingBlocks ID helper (UUIDv4)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Result.Failure<{EntityName}>({EntityName}Errors.NameRequired);
        return new {EntityName}(id, name.Trim());
    }
}
```

### `{ModuleName}.Domain/{EntityName}s/{EntityName}.cs` — anonymous data (Responses, Conversations)
```csharp
using BuildingBlocks.Primitives;

namespace {ModuleName}.Domain.{EntityName}s;

/// Anonymous: no author, no identity, no timestamp. Dates only, random v4 id.
public sealed class {EntityName} : Entity<Guid>, IAnonymousEntity
{
    private {EntityName}() { }   // EF Core

    private {EntityName}(Guid id, byte[] encryptedText, DateOnly sentOn) : base(id)
    {
        EncryptedText = encryptedText;
        SentOn = sentOn;
    }

    public byte[] EncryptedText { get; private set; } = [];
    public DateOnly SentOn { get; private set; }

    public static {EntityName} Create(Guid id, byte[] encryptedText, DateOnly today) =>   // id: UUIDv4, today: IClock.Today
        new(id, encryptedText, today);                                                   // never Guid.CreateVersion7() (embeds time)
}
```

### `{ModuleName}.Domain/{EntityName}s/{EntityName}Errors.cs`
```csharp
using BuildingBlocks.Primitives.Results;

namespace {ModuleName}.Domain.{EntityName}s;

public static class {EntityName}Errors
{
    public static readonly Error NameRequired =
        Error.Validation("{ModuleName}.{EntityName}NameRequired", "Name is required.");

    // Never interpolate user content, keys or identities into error messages.
    public static Error NotFound(Guid id) =>
        Error.NotFound("{ModuleName}.{EntityName}NotFound", $"{EntityName} '{id}' was not found.");
}
```

### `{ModuleName}.Domain/{EntityName}s/I{EntityName}Repository.cs`
```csharp
using BuildingBlocks.Primitives.Persistence;

namespace {ModuleName}.Domain.{EntityName}s;

public interface I{EntityName}Repository : IRepository<{EntityName}, Guid>
{
    Task<List<{EntityName}>> GetAllAsync(CancellationToken cancellationToken = default);
}
```

> `IRepository<,>` lives in `BuildingBlocks.Primitives` so Domain never references BuildingBlocks (D-12).

---

## 3. Application project

### `{ModuleName}.Application/{ModuleName}.Application.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk">

  <ItemGroup>
    <ProjectReference Include="..\{ModuleName}.Domain\{ModuleName}.Domain.csproj" />
    <ProjectReference Include="..\{ModuleName}.Contracts\{ModuleName}.Contracts.csproj" />
    <ProjectReference Include="..\..\..\BuildingBlocks\BuildingBlocks.csproj" />
    <!-- Cross-module: only other modules' Contracts, e.g. -->
    <!-- <ProjectReference Include="..\..\Identity\Identity.Contracts\Identity.Contracts.csproj" /> -->
  </ItemGroup>

  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>

</Project>
```

MediatR and FluentValidation come through `BuildingBlocks` (D-16 decides the MediatR version).

### `Abstractions/I{ModuleName}UnitOfWork.cs`
```csharp
using BuildingBlocks.Application.Persistence;

namespace {ModuleName}.Application.Abstractions;

public interface I{ModuleName}UnitOfWork : IUnitOfWork;
```

### `{EntityName}s/Create{EntityName}/Create{EntityName}Command.cs`
```csharp
using BuildingBlocks.Application.Messaging;

namespace {ModuleName}.Application.{EntityName}s.Create{EntityName};

public sealed record Create{EntityName}Command(string Name) : ICommand<Guid>;
```

### `{EntityName}s/Create{EntityName}/Create{EntityName}CommandHandler.cs`
```csharp
using BuildingBlocks.Application.Audit;
using BuildingBlocks.Application.Messaging;
using BuildingBlocks.Application.Time;
using BuildingBlocks.Primitives.Results;
using {ModuleName}.Application.Abstractions;
using {ModuleName}.Domain.{EntityName}s;

namespace {ModuleName}.Application.{EntityName}s.Create{EntityName};

public sealed class Create{EntityName}CommandHandler(
    I{EntityName}Repository repository,
    I{ModuleName}UnitOfWork unitOfWork,
    IIdGenerator ids,
    IAuditLog auditLog) : ICommandHandler<Create{EntityName}Command, Guid>
{
    public async Task<Result<Guid>> Handle(Create{EntityName}Command command, CancellationToken cancellationToken)
    {
        var result = {EntityName}.Create(ids.NewId(), command.Name);
        if (result.IsFailure)
            return Result.Failure<Guid>(result.Error);

        repository.Add(result.Value);
        auditLog.Record(AuditAction.Create{EntityName}, $"{module_lower}:{result.Value.Id}");   // HR action only
        await unitOfWork.SaveChangesAsync(cancellationToken);                                 // one transaction
        return result.Value.Id;
    }
}
```

Drop `IAuditLog` for employee-initiated commands; it records HR actions only.

### `{EntityName}s/Create{EntityName}/Create{EntityName}CommandValidator.cs`
```csharp
using FluentValidation;

namespace {ModuleName}.Application.{EntityName}s.Create{EntityName};

public sealed class Create{EntityName}CommandValidator : AbstractValidator<Create{EntityName}Command>
{
    public Create{EntityName}CommandValidator() =>
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
}
```

### `{EntityName}s/Get{EntityName}s/Get{EntityName}sQuery.cs`
```csharp
using BuildingBlocks.Application.Messaging;

namespace {ModuleName}.Application.{EntityName}s.Get{EntityName}s;

public sealed record Get{EntityName}sQuery : IQuery<List<{EntityName}Response>>;
public sealed record {EntityName}Response(Guid Id, string Name);
```

### `{EntityName}s/Get{EntityName}s/Get{EntityName}sQueryHandler.cs`
```csharp
using BuildingBlocks.Application.Messaging;
using BuildingBlocks.Primitives.Results;
using {ModuleName}.Domain.{EntityName}s;

namespace {ModuleName}.Application.{EntityName}s.Get{EntityName}s;

public sealed class Get{EntityName}sQueryHandler(I{EntityName}Repository repository)
    : IQueryHandler<Get{EntityName}sQuery, List<{EntityName}Response>>
{
    public async Task<Result<List<{EntityName}Response>>> Handle(Get{EntityName}sQuery query, CancellationToken cancellationToken)
    {
        var items = await repository.GetAllAsync(cancellationToken);
        return items.Select(x => new {EntityName}Response(x.Id, x.Name)).ToList();
    }
}
```

### `AssemblyReference.cs`
```csharp
namespace {ModuleName}.Application;
public sealed class AssemblyReference;
```

---

## 4. Infrastructure project (persisted module)

### `{ModuleName}.Infrastructure/{ModuleName}.Infrastructure.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk">

  <ItemGroup>
    <ProjectReference Include="..\{ModuleName}.Application\{ModuleName}.Application.csproj" />
    <ProjectReference Include="..\{ModuleName}.Domain\{ModuleName}.Domain.csproj" />
    <ProjectReference Include="..\..\..\BuildingBlocks\BuildingBlocks.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Npgsql.EntityFrameworkCore.PostgreSQL" Version="{pinned}" />
    <PackageReference Include="EFCore.NamingConventions" Version="{pinned}" />   <!-- snake_case tables/columns -->
    <PackageReference Include="Microsoft.EntityFrameworkCore.Design" Version="{pinned}">
      <PrivateAssets>all</PrivateAssets>
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
    </PackageReference>
  </ItemGroup>

  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>

</Project>
```

### `Persistence/{ModuleName}DbContext.cs`
```csharp
using BuildingBlocks.Infrastructure.Audit;
using BuildingBlocks.Application.Time;
using BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using {ModuleName}.Application.Abstractions;
using {ModuleName}.Domain.{EntityName}s;

namespace {ModuleName}.Infrastructure.Persistence;

public sealed class {ModuleName}DbContext(DbContextOptions<{ModuleName}DbContext> options, AuditBuffer auditBuffer, IClock clock)
    : BaseDbContext(options, auditBuffer, clock), I{ModuleName}UnitOfWork
{
    public const string Schema = DbSchemas.{ModuleName};   // "{module_lower}", created by 01-modules.sh

    public DbSet<{EntityName}> {EntityName}s => Set<{EntityName}>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);           // maps the shared HR audit entity (excluded from this context's migrations)
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof({ModuleName}DbContext).Assembly);
    }
}
```

### `Persistence/{ModuleName}DbContextFactory.cs` (design time)
See `crewvoice-dotnet-domain-ef` §5. Reads `ConnectionStrings:{ModuleName}Migrations` from user secrets/environment.

### `Persistence/Configurations/{EntityName}Configuration.cs`
```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using {ModuleName}.Domain.{EntityName}s;

namespace {ModuleName}.Infrastructure.Persistence.Configurations;

public sealed class {EntityName}Configuration : IEntityTypeConfiguration<{EntityName}>
{
    public void Configure(EntityTypeBuilder<{EntityName}> builder)
    {
        builder.ToTable("{entity_snake}");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();   // ids come from the domain (v4)
        builder.Property(x => x.Name).IsRequired().HasMaxLength(200);
    }
}
```

### `Persistence/{EntityName}Repository.cs`
```csharp
using BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using {ModuleName}.Domain.{EntityName}s;

namespace {ModuleName}.Infrastructure.Persistence;

public sealed class {EntityName}Repository({ModuleName}DbContext dbContext)
    : BaseRepository<{EntityName}, Guid, {ModuleName}DbContext>(dbContext), I{EntityName}Repository
{
    public async Task<List<{EntityName}>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await DbSet.AsNoTracking().ToListAsync(cancellationToken);
}
```

### `Extensions/{ModuleName}Module.cs`
```csharp
using BuildingBlocks.Application.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using {ModuleName}.Application.Abstractions;
using {ModuleName}.Domain.{EntityName}s;
using {ModuleName}.Infrastructure.Persistence;

namespace {ModuleName}.Infrastructure.Extensions;

public static class {ModuleName}Module
{
    public static IServiceCollection Add{ModuleName}Module(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<{ModuleName}DbContext>(opts =>
            opts.UseNpgsql(
                    configuration.GetConnectionString("{ModuleName}")
                        ?? throw new InvalidOperationException("Connection string '{ModuleName}' is missing."),
                    npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", {ModuleName}DbContext.Schema))
                .UseSnakeCaseNamingConvention());   // EFCore.NamingConventions: same choice in every module
        // Never: EnableSensitiveDataLogging(), "Include Error Detail=true"

        services.AddScoped<I{ModuleName}UnitOfWork>(sp => sp.GetRequiredService<{ModuleName}DbContext>());
        services.AddScoped<I{EntityName}Repository, {EntityName}Repository>();
        // services.AddScoped<I{EntityName}Lookup, {EntityName}Lookup>();   // Contracts implementation, if any

        services.AddApplication(typeof(Application.AssemblyReference).Assembly);
        return services;
    }
}
```

---

## 5. Infrastructure project (stateless module, e.g. Identity)

No DbContext, no repositories, no schema, no DB role.

```csharp
namespace Identity.Infrastructure.Extensions;

public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        services.AddScoped<IParticipationKeyProvider, HmacParticipationKeyProvider>();
        services.AddScoped<IOwnerKeyProvider, HmacOwnerKeyProvider>();
        services.AddScoped<IEmployeeDirectory, GraphEmployeeDirectory>();
        services.AddApplication(typeof(Application.AssemblyReference).Assembly);
        return services;
    }
}
```

Implementations: `crewvoice-dotnet-authentication` (current user, Graph) and `crewvoice-dotnet-cryptography` (HMAC keys).

---

## 6. Api project

### `{ModuleName}.Api/{ModuleName}.Api.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk">

  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\{ModuleName}.Application\{ModuleName}.Application.csproj" />
    <ProjectReference Include="..\..\..\BuildingBlocks\BuildingBlocks.csproj" />
  </ItemGroup>

  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>

</Project>
```

### `{ModuleName}Endpoints.cs`
```csharp
using BuildingBlocks.Api;
using BuildingBlocks.Api.Authorization;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using {ModuleName}.Application.{EntityName}s.Create{EntityName};
using {ModuleName}.Application.{EntityName}s.Get{EntityName}s;

namespace {ModuleName}.Api;

public static class {ModuleName}Endpoints
{
    public static IEndpointRouteBuilder Map{ModuleName}Endpoints(this IEndpointRouteBuilder app)
    {
        var hr = app.MapGroup("/api/{module_lower}")
            .WithTags("{ModuleName}")
            .RequireAuthorization(Policies.Hr);      // route prefix pending D-8

        hr.MapPost("/", async Task<Results<Created<IdResponse>, ProblemHttpResult>> (
            Create{EntityName}Request request, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new Create{EntityName}Command(request.Name), ct);
            return result.IsSuccess
                ? TypedResults.Created($"/api/{module_lower}/{result.Value}", new IdResponse(result.Value))
                : result.ToProblem();
        })
        .WithSummary("Create a {EntityName}");

        hr.MapGet("/", async Task<Results<Ok<List<{EntityName}Response>>, ProblemHttpResult>> (
            ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new Get{EntityName}sQuery(), ct);
            return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
        })
        .WithSummary("List {EntityName}s");

        return app;
    }
}

public sealed record Create{EntityName}Request(string Name);
public sealed record IdResponse(Guid Id);
```

### `AssemblyReference.cs`
```csharp
namespace {ModuleName}.Api;
public sealed class AssemblyReference;
```
