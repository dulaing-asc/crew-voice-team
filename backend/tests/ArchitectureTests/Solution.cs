using System.Reflection;

namespace ArchitectureTests;

/// <summary>
/// The modules and projects the rules apply to. Assemblies are loaded through
/// each project's AssemblyReference marker. Add a new module here and to the
/// project references of this test project.
/// </summary>
internal static class Solution
{
    public static readonly string[] Modules = ["Identity", "Surveys", "Responses", "Feedback"];

    public static readonly string[] Layers = ["Contracts", "Api", "Application", "Domain", "Infrastructure"];

    public static readonly Assembly BuildingBlocks = global::BuildingBlocks.AssemblyReference.Assembly;

    public static readonly Assembly Host = global::Host.AssemblyReference.Assembly;

    private static readonly Dictionary<string, Assembly> ModuleAssemblies = new Assembly[]
    {
        Identity.Contracts.AssemblyReference.Assembly,
        Identity.Api.AssemblyReference.Assembly,
        Identity.Application.AssemblyReference.Assembly,
        Identity.Domain.AssemblyReference.Assembly,
        Identity.Infrastructure.AssemblyReference.Assembly,
        Surveys.Contracts.AssemblyReference.Assembly,
        Surveys.Api.AssemblyReference.Assembly,
        Surveys.Application.AssemblyReference.Assembly,
        Surveys.Domain.AssemblyReference.Assembly,
        Surveys.Infrastructure.AssemblyReference.Assembly,
        Responses.Contracts.AssemblyReference.Assembly,
        Responses.Api.AssemblyReference.Assembly,
        Responses.Application.AssemblyReference.Assembly,
        Responses.Domain.AssemblyReference.Assembly,
        Responses.Infrastructure.AssemblyReference.Assembly,
        Feedback.Contracts.AssemblyReference.Assembly,
        Feedback.Api.AssemblyReference.Assembly,
        Feedback.Application.AssemblyReference.Assembly,
        Feedback.Domain.AssemblyReference.Assembly,
        Feedback.Infrastructure.AssemblyReference.Assembly,
    }.ToDictionary(a => a.GetName().Name!);

    public static Assembly Assembly(string module, string layer) => ModuleAssemblies[$"{module}.{layer}"];

    public static IEnumerable<Assembly> AssembliesOf(string module) =>
        Layers.Select(layer => Assembly(module, layer));

    public static IEnumerable<Assembly> AllAssemblies() =>
        ModuleAssemblies.Values.Append(BuildingBlocks).Append(Host);

    /// <summary>Namespaces of another module's Api, Application, Domain and Infrastructure.</summary>
    public static string[] InternalsOfOtherModules(string module) =>
        Modules.Where(other => other != module)
            .SelectMany(other => Layers.Where(l => l != "Contracts").Select(l => $"{other}.{l}"))
            .ToArray();

    /// <summary>Every project namespace in the backend except <paramref name="except"/>.</summary>
    public static string[] AllProjectNamespacesExcept(string except) =>
        Modules.SelectMany(m => Layers.Select(l => $"{m}.{l}"))
            .Append("BuildingBlocks")
            .Append("Host.")
            .Where(ns => ns != except)
            .ToArray();

    public static TheoryData<string> ModuleNames()
    {
        var data = new TheoryData<string>();
        foreach (var module in Modules)
        {
            data.Add(module);
        }

        return data;
    }
}
