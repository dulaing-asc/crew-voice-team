using System.Xml.Linq;

namespace ArchitectureTests;

/// <summary>
/// Project reference rules from .claude/rules/backend-modules.md, read from
/// the .csproj files. NetArchTest only sees references that code uses, so an
/// unused but forbidden reference would slip past it.
/// </summary>
public class ProjectReferenceTests
{
    public static TheoryData<string> Modules => Solution.ModuleNames();

    [Fact]
    public void ModuleList_ComparedWithSourceFolders_Matches()
    {
        var folders = Directory.GetDirectories(Path.Combine(BackendRoot, "src", "Modules"))
            .Select(Path.GetFileName)
            .Order();

        Assert.Equal(Solution.Modules.Order(), folders);
    }

    [Theory, MemberData(nameof(Modules))]
    public void Contracts_AnyModule_HasNoProjectReferences(string module) =>
        Assert.Empty(ProjectReferences(Csproj(module, "Contracts")));

    [Theory, MemberData(nameof(Modules))]
    public void Domain_AnyModule_HasNoProjectReferences(string module) =>
        Assert.Empty(ProjectReferences(Csproj(module, "Domain")));

    [Theory, MemberData(nameof(Modules))]
    public void Application_AnyModule_ReferencesOwnDomainContractsAndOtherContractsOnly(string module)
    {
        var allowed = Solution.Modules
            .Where(other => other != module)
            .Select(other => $"{other}.Contracts")
            .Concat([$"{module}.Domain", $"{module}.Contracts", "BuildingBlocks"]);

        AssertOnlyAllowed(Csproj(module, "Application"), allowed);
    }

    [Theory, MemberData(nameof(Modules))]
    public void Infrastructure_AnyModule_ReferencesOwnApplicationAndDomainOnly(string module) =>
        AssertOnlyAllowed(
            Csproj(module, "Infrastructure"),
            [$"{module}.Application", $"{module}.Domain", "BuildingBlocks"]);

    [Theory, MemberData(nameof(Modules))]
    public void Api_AnyModule_ReferencesOwnApplicationAndContractsOnly(string module) =>
        AssertOnlyAllowed(
            Csproj(module, "Api"),
            [$"{module}.Application", $"{module}.Contracts", "BuildingBlocks"]);

    [Fact]
    public void BuildingBlocks_Always_ReferencesNoProject() =>
        Assert.Empty(ProjectReferences(Path.Combine(BackendRoot, "src", "BuildingBlocks", "BuildingBlocks.csproj")));

    [Fact]
    public void Host_Always_ReferencesModuleApiAndInfrastructureOnly()
    {
        var allowed = Solution.Modules
            .SelectMany(m => new[] { $"{m}.Api", $"{m}.Infrastructure" })
            .Append("BuildingBlocks");

        AssertOnlyAllowed(Path.Combine(BackendRoot, "src", "Host", "Host.csproj"), allowed);
    }

    [Fact]
    public void Identity_AnyLayer_HasNoPersistencePackages()
    {
        var packages = Solution.Layers
            .SelectMany(layer => XDocument.Load(Csproj("Identity", layer)).Descendants("PackageReference"))
            .Select(e => e.Attribute("Include")?.Value ?? string.Empty);

        Assert.DoesNotContain(packages, p =>
            p.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
            p.StartsWith("Npgsql", StringComparison.Ordinal));
    }

    private static readonly string BackendRoot = FindBackendRoot();

    private static string Csproj(string module, string layer) =>
        Path.Combine(BackendRoot, "src", "Modules", module, $"{module}.{layer}", $"{module}.{layer}.csproj");

    private static List<string> ProjectReferences(string csproj) =>
        XDocument.Load(csproj)
            .Descendants("ProjectReference")
            .Select(e => Path.GetFileNameWithoutExtension(e.Attribute("Include")!.Value.Replace('\\', '/')))
            .ToList();

    private static void AssertOnlyAllowed(string csproj, IEnumerable<string> allowed)
    {
        var allowedSet = allowed.ToHashSet();
        var forbidden = ProjectReferences(csproj).Where(r => !allowedSet.Contains(r)).ToList();

        Assert.True(
            forbidden.Count == 0,
            $"{Path.GetFileName(csproj)} has forbidden references: {string.Join(", ", forbidden)}");
    }

    private static string FindBackendRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CrewVoice.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName
            ?? throw new InvalidOperationException("CrewVoice.slnx not found above the test output folder.");
    }
}
