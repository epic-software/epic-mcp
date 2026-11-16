using System.Reflection;
using System.Text.RegularExpressions;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Testing;
using Xunit;

namespace Epic.Architecture.Tests;

/// <summary>
/// Keeps capability actions typed: tools demand constants, and every declared capability is one of those constants.
/// </summary>
[Trait("Boundary", "Architecture")]
public sealed partial class CapabilityActionTests
{
    /// <summary>
    /// Demanded by a tool, never dispatched over HTTP, so it is deliberately not a declared module capability.
    /// </summary>
    private static readonly string[] s_toolOnlyActions = ["reviews.publish"];

    [GeneratedRegex("""\.(Demand|Allows)\(\s*"m""", RegexOptions.CultureInvariant)]
    private static partial Regex LiteralDemand();

    [Fact, Trait("Requirement", "authorization")]
    public void ModuleSources_DemandCapabilities_ThroughConstantsOnly()
    {
        var root = Path.Combine(RepositoryPaths.Root, "src");

        var offenders = Directory.EnumerateDirectories(root, "Epic.Modules.*")
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment is "bin" or "obj"))
            .Where(file => LiteralDemand().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(root, file))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact, Trait("Requirement", "authorization")]
    public void DeclaredCapabilities_MatchTheModuleActionConstants()
    {
        IReadOnlyList<IMcpModule> modules = ModuleComposition.Create(ModuleCatalog.Registrations.Select(registration => registration.Id).ToArray(), ModuleCatalog.Registrations);

        var constants = modules.Select(module => module.GetType().Assembly).Distinct()
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsClass && type.IsAbstract && type.IsSealed && type.Name.EndsWith("Actions", StringComparison.Ordinal))
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);
        var declared = modules.SelectMany(module => module.Capabilities.Select(capability => capability.Action)).ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(declared);
        Assert.True(declared.IsSubsetOf(constants), "Declared without a constant: " + string.Join(", ", declared.Except(constants)));
        Assert.True(constants.Except(declared).ToHashSet(StringComparer.Ordinal).SetEquals(s_toolOnlyActions),
            "Constants without a declaration: " + string.Join(", ", constants.Except(declared).Except(s_toolOnlyActions)));
    }
}
