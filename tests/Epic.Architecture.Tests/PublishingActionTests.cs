using System.Reflection;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;

namespace Epic.Architecture.Tests;

/// <summary>
/// Keeps the host's list of publishing actions equal to actions the modules really demand.
/// </summary>
/// <remarks>
/// The host cannot reference a module's action constants, so it names the publishing actions itself. A renamed
/// module constant would otherwise leave the publishing budget guarding a name nothing demands.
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
        IReadOnlyList<IMcpModule> modules = ModuleComposition.Create(ModuleCatalog.Registrations.Select(registration => registration.Id).ToArray(), ModuleCatalog.Registrations);
        var constants = modules.Select(module => module.GetType().Assembly).Distinct()
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsClass && type.IsAbstract && type.IsSealed && type.Name.EndsWith("Actions", StringComparison.Ordinal))
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

        // Act
        IReadOnlySet<string> actual = RateLimitedAuthorization.PublishingActions;

        // Assert
        await Assert.That(actual).IsNotEmpty();
        await Assert.That(actual.IsSubsetOf(constants)).IsTrue().Because("Budgeted without a module constant: " + string.Join(", ", actual.Except(constants)));
    }
}
