using System.Reflection;
using System.Text.RegularExpressions;
using Epic.Index;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;
using Epic.Testing;
using Epic.Workspace.Contracts;

namespace Epic.Architecture.Tests;

/// <summary>
/// Keeps capability actions typed: tools demand constants, and every declared capability is one of those constants.
/// </summary>
[Property("Boundary", "Architecture")]
public sealed partial class CapabilityActionTests
{
    private static string Sut => RepositoryPaths.Root;

    [GeneratedRegex("""\.\s*(Demand|Allows)\s*\(\s*[$@]{0,2}\x22""", RegexOptions.CultureInvariant)]
    private static partial Regex LiteralDemand();

    [Test, Property("Requirement", "authorization")]
    public async Task ModuleSources_DemandCapabilities_ThroughConstantsOnly()
    {
        // Arrange
        var root = Path.Combine(Sut, "src");

        // Act
        var offenders = Directory.EnumerateDirectories(root, "Epic.Modules.*")
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment is "bin" or "obj"))
            .Where(file => LiteralDemand().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(root, file))
            .ToArray();

        // Assert
        await Assert.That(offenders).IsEmpty();
    }

    [Test, Property("Requirement", "authorization")]
    public async Task LiteralDemand_RecognizesCurrentCapabilityNames()
    {
        await Assert.That(LiteralDemand().IsMatch("""authorization.Demand("workspace.open")""")).IsTrue();
        await Assert.That(LiteralDemand().IsMatch("authorization.Demand(WorkspaceActions.Read)")).IsFalse();
    }

    /// <summary>
    /// Verifies that HTTP and tool-only declarations account for every module action constant.
    /// </summary>
    [Test, Property("Requirement", "authorization")]
    public async Task DeclaredCapabilities_MatchTheModuleActionConstants()
    {
        // Arrange
        IReadOnlyList<IMcpModule> modules = ModuleComposition.Create(ModuleCatalog.Registrations(NoDatabase.Path).Select(registration => registration.Id).ToArray(), ModuleCatalog.Registrations(NoDatabase.Path));

        // Workspace and Index keep their action names with the application operations that demand them.
        var constants = modules.Select(module => module.GetType().Assembly).Append(typeof(WorkspaceActions).Assembly)
            .Append(typeof(IndexActions).Assembly).Distinct()
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsClass && type.IsAbstract && type.IsSealed && type.Name.EndsWith("Actions", StringComparison.Ordinal))
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

        // Act
        var declared = modules.SelectMany(module => module.Capabilities.Select(capability => capability.Action)
            .Concat(module.ToolOnlyActions)).ToHashSet(StringComparer.Ordinal);

        // Assert
        await Assert.That(declared).IsNotEmpty();
        await Assert.That(declared.IsSubsetOf(constants)).IsTrue().Because("Declared without a constant: " + string.Join(", ", declared.Except(constants)));
        await Assert.That(constants.IsSubsetOf(declared)).IsTrue().Because("Constants without a declaration: " + string.Join(", ", constants.Except(declared)));
    }
}
