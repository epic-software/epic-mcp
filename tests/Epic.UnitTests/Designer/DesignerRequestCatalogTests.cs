using Epic.Designer.Requests;
using Epic.Modules.Designer.Requests;
using Epic.Requests;
using Epic.Testing;

namespace Epic.UnitTests.Designer;

/// <summary>
/// Verifies the registry of the typed Designer requests in each kind of installation: which types it offers, and
/// which actions each demands.
/// </summary>
public sealed class DesignerRequestCatalogTests
{
    private static readonly string[] s_all =
    [
        "designer.save_domain", "designer.save_concept", "designer.create_member", "designer.save_field", "designer.remove_field",
        "designer.save_relationship", "designer.remove_relationship", "designer.create_scenario", "designer.save_scenario",
        "designer.reorder_scenarios", "designer.set_scenario_flow", "designer.save_flow", "designer.edit_requirement",
        "designer.link_requirement", "designer.unlink_requirement"
    ];

    private static readonly string[] s_shared =
    [
        "designer.save_domain", "designer.save_concept", "designer.create_member", "designer.save_field",
        "designer.save_relationship", "designer.create_scenario", "designer.save_scenario",
        "designer.reorder_scenarios", "designer.set_scenario_flow", "designer.save_flow", "designer.edit_requirement",
        "designer.link_requirement"
    ];

    [Test]
    [EpicRequirement("designer-typed-requests")]
    [Arguments(InstallationKind.Standalone)]
    [Arguments(InstallationKind.Connected)]
    public async Task Create_OnAPersonalComputer_OffersFifteenTypesThatDemandBothWriteActions(InstallationKind kind)
    {
        // Act
        RequestRegistry<DesignerRequestOperations> registry = DesignerRequestCatalog.Create(kind);

        // Assert
        await Assert.That(registry.TypeNames).IsEquivalentTo(s_all, CollectionOrdering.Matching);
        await Assert.That(registry.Requests.Select(request => string.Join(" ", request.Actions)).Distinct())
            .IsEquivalentTo(["workspace.write designer.write"]);
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task Create_OnASharedHost_OffersTwelveTypesWithoutRemovalsThatDemandDesignerWrite()
    {
        // Act
        RequestRegistry<DesignerRequestOperations> registry = DesignerRequestCatalog.Create(InstallationKind.Shared);

        // Assert
        await Assert.That(registry.TypeNames).IsEquivalentTo(s_shared, CollectionOrdering.Matching);
        await Assert.That(registry.Requests.Select(request => string.Join(" ", request.Actions)).Distinct())
            .IsEquivalentTo(["designer.write"]);
    }
}
