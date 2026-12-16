using System.Text.RegularExpressions;
using Epic.Designer.Requests;
using Epic.Modules.Designer.Composition;
using Epic.Modules.Designer.Requests;
using Epic.Requests;
using Epic.Testing;

namespace Epic.UnitTests.Designer;

/// <summary>
/// Verifies that the contracts of the typed Designer requests point a model only at the tools every kind of
/// installation offers, so a shared host that lists no other Designer tool never sends a model to one it lacks.
/// </summary>
public sealed class DesignerRequestContractTextTests
{
    private static readonly string[] s_offeredEverywhere = ["designer_catalog", "designer_read", "designer_change"];

    /// <summary>
    /// The catalogue and every contract of every kind name no Designer tool other than designer_catalog,
    /// designer_read and designer_change.
    /// </summary>
    /// <param name="kind">The kind of installation whose registry is read.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    [Arguments(InstallationKind.Standalone)]
    [Arguments(InstallationKind.Connected)]
    [Arguments(InstallationKind.Shared)]
    public async Task Contracts_EveryKind_NameOnlyTheToolsEveryInstallationOffers(InstallationKind kind)
    {
        // Arrange
        string[] otherTools =
        [
            .. LocalDesignerModule.Create(NoDatabase.Path).Features
                .Where(feature => feature.Kind == "tool" && !s_offeredEverywhere.Contains(feature.Name))
                .Select(feature => feature.Name)
        ];
        RequestRegistry<DesignerRequestOperations> registry = DesignerRequestCatalog.Create(kind);

        // Act
        string[] texts =
        [
            RequestContracts.Catalogue(registry, "designer_change"),
            .. registry.Requests.Select(request => RequestContracts.Contract(request))
        ];

        // Assert
        await Assert.That(otherTools.Where(tool => texts.Any(text => Regex.IsMatch(text, $@"\b{tool}\b", RegexOptions.CultureInvariant))))
            .IsEmpty();
    }
}
