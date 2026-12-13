using System.Reflection;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;

namespace Epic.Architecture.Tests;

/// <summary>
/// Keeps the host's lists of publishing and sharing actions equal to actions the modules really demand.
/// </summary>
/// <remarks>
/// The host cannot reference a module's action constants, so it names the actions with a budget itself. A renamed
/// module constant would otherwise leave a budget guarding a name nothing demands.
/// </remarks>
[Property("Boundary", "Architecture")]
public sealed class PublishingActionTests
{
    /// <summary>
    /// Every action with a publishing budget is an action constant of a catalog module.
    /// </summary>
    [Test, Property("Requirement", "publishing-budget")]
    public async Task PublishingActions_AreActionConstantsOfTheModules()
    {
        // Arrange
        HashSet<string> constants = ActionConstants();

        // Act
        IReadOnlySet<string> actual = RateLimitedAuthorization.PublishingActions;

        // Assert
        await Assert.That(actual).IsNotEmpty();
        await Assert.That(actual.IsSubsetOf(constants)).IsTrue().Because("Budgeted without a module constant: " + string.Join(", ", actual.Except(constants)));
    }

    /// <summary>
    /// Every action with a sharing budget is an action constant of a catalog module, and no action has both budgets.
    /// </summary>
    [Test, Property("Requirement", "REQ-C22")]
    public async Task SharingActions_AreActionConstantsOfTheModules()
    {
        // Arrange
        HashSet<string> constants = ActionConstants();

        // Act
        IReadOnlySet<string> actual = RateLimitedAuthorization.SharingActions;

        // Assert
        await Assert.That(actual).IsNotEmpty();
        await Assert.That(actual.IsSubsetOf(constants)).IsTrue().Because("Budgeted without a module constant: " + string.Join(", ", actual.Except(constants)));
        await Assert.That(actual.Intersect(RateLimitedAuthorization.PublishingActions)).IsEmpty();
    }

    // The string constants of the static classes whose name ends in Actions, in the assemblies of the catalog modules
    // and in the assembly of Index, which keeps its action names with the request types that demand them.
    private static HashSet<string> ActionConstants()
    {
        IReadOnlyList<IMcpModule> modules = ModuleComposition.Create(ModuleCatalog.Registrations(Epic.Testing.NoDatabase.Path).Select(registration => registration.Id).ToArray(), ModuleCatalog.Registrations(Epic.Testing.NoDatabase.Path));
        return modules.Select(module => module.GetType().Assembly).Append(typeof(Epic.Index.IndexActions).Assembly).Distinct()
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsClass && type.IsAbstract && type.IsSealed && type.Name.EndsWith("Actions", StringComparison.Ordinal))
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);
    }
}
