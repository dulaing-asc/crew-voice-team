using NetArchTest.Rules;

namespace ArchitectureTests;

/// <summary>
/// Type-level dependency rules from .claude/rules/backend-modules.md, checked
/// with NetArchTest. They see only dependencies that code actually uses;
/// ProjectReferenceTests checks the .csproj references.
/// </summary>
public class ModuleBoundaryTests
{
    private static readonly string[] Frameworks =
        ["Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Npgsql", "MediatR"];

    public static TheoryData<string> Modules => Solution.ModuleNames();

    [Theory, MemberData(nameof(Modules))]
    public void Module_AnyLayer_DoesNotDependOnOtherModulesInternals(string module)
    {
        var result = Types.InAssemblies(Solution.AssembliesOf(module))
            .ShouldNot().HaveDependencyOnAny([.. Solution.InternalsOfOtherModules(module), "Host."])
            .GetResult();

        AssertPasses(result);
    }

    [Theory, MemberData(nameof(Modules))]
    public void Contracts_AnyModule_DependsOnNothing(string module)
    {
        var result = Types.InAssembly(Solution.Assembly(module, "Contracts"))
            .ShouldNot().HaveDependencyOnAny(
                [.. Solution.AllProjectNamespacesExcept($"{module}.Contracts"), .. Frameworks])
            .GetResult();

        AssertPasses(result);
    }

    [Theory, MemberData(nameof(Modules))]
    public void Domain_AnyModule_DependsOnNothing(string module)
    {
        var result = Types.InAssembly(Solution.Assembly(module, "Domain"))
            .ShouldNot().HaveDependencyOnAny(
                [.. Solution.AllProjectNamespacesExcept($"{module}.Domain"), .. Frameworks])
            .GetResult();

        AssertPasses(result);
    }

    [Theory, MemberData(nameof(Modules))]
    public void Application_AnyModule_DoesNotDependOnInfrastructureOrApi(string module)
    {
        var result = Types.InAssembly(Solution.Assembly(module, "Application"))
            .ShouldNot().HaveDependencyOnAny($"{module}.Infrastructure", $"{module}.Api")
            .GetResult();

        AssertPasses(result);
    }

    [Theory, MemberData(nameof(Modules))]
    public void Api_AnyModule_DoesNotDependOnInfrastructure(string module)
    {
        var result = Types.InAssembly(Solution.Assembly(module, "Api"))
            .ShouldNot().HaveDependencyOn($"{module}.Infrastructure")
            .GetResult();

        AssertPasses(result);
    }

    [Theory, MemberData(nameof(Modules))]
    public void Infrastructure_AnyModule_DoesNotDependOnApi(string module)
    {
        var result = Types.InAssembly(Solution.Assembly(module, "Infrastructure"))
            .ShouldNot().HaveDependencyOn($"{module}.Api")
            .GetResult();

        AssertPasses(result);
    }

    [Fact]
    public void BuildingBlocks_Always_DependsOnNoModule()
    {
        var result = Types.InAssembly(Solution.BuildingBlocks)
            .ShouldNot().HaveDependencyOnAny([.. Solution.AllProjectNamespacesExcept("BuildingBlocks")])
            .GetResult();

        AssertPasses(result);
    }

    [Fact]
    public void Host_Always_UsesOnlyModuleApiAndInfrastructure()
    {
        var forbidden = Solution.Modules
            .SelectMany(m => new[] { $"{m}.Contracts", $"{m}.Application", $"{m}.Domain" })
            .ToArray();

        var result = Types.InAssembly(Solution.Host)
            .ShouldNot().HaveDependencyOnAny(forbidden)
            .GetResult();

        AssertPasses(result);
    }

    [Fact]
    public void Identity_AnyLayer_HasNoPersistenceDependency()
    {
        // Identity is stateless: it stores nothing, so it has no DbContext.
        var result = Types.InAssemblies(Solution.AssembliesOf("Identity"))
            .ShouldNot().HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Npgsql")
            .GetResult();

        AssertPasses(result);
    }

    [Fact]
    public void Backend_AnyProject_UsesNoMessageBroker()
    {
        // Modules call each other in-process through Contracts.
        var result = Types.InAssemblies(Solution.AllAssemblies())
            .ShouldNot().HaveDependencyOnAny("MassTransit", "RabbitMQ", "Azure.Messaging.ServiceBus")
            .GetResult();

        AssertPasses(result);
    }

    private static void AssertPasses(TestResult result) =>
        Assert.True(
            result.IsSuccessful,
            "Types that break the rule: " + string.Join(", ", result.FailingTypeNames ?? []));
}
