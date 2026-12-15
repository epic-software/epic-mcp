using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;
using Epic.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Verifies selection before construction and preserves the single-release lifecycle boundary.
/// </summary>
[Property("Requirement", "static-composition")]
public sealed class ModuleCompositionTests
{
    private static Func<IReadOnlyList<string>, IReadOnlyList<ModuleRegistration>, IReadOnlyList<IMcpModule>> Sut => ModuleComposition.Create;

    /// <summary>
    /// Makes incomplete selection fail before any module constructor runs.
    /// </summary>
    [Test]
    [Arguments("unknown", "MOD001")]
    [Arguments("reviews", "MOD012")]
    public async Task Create_InvalidSelection_DoesNotInvokeAnyFactory(string selected, string code)
    {
        // Arrange
        var calls = new List<string>();
        ModuleRegistration[] registrations =
        [
            new("workspace", [], () => Make("workspace", calls)),
            new("workspace-catalog", ["workspace"], () => Make("workspace-catalog", calls)),
            new("reviews", ["workspace", "workspace-catalog"], () => Make("reviews", calls))
        ];

        // Act
        Func<IReadOnlyList<IMcpModule>> act = () => Sut(["workspace", selected], registrations);

        // Assert
        ModuleException error = (await Assert.That(act).ThrowsExactly<ModuleException>())!;

        await Assert.That(error.Code).IsEqualTo(code);
        await Assert.That(calls).IsEmpty();
    }

    /// <summary>
    /// Keeps disabled constructors inactive and orders selected dependencies before consumers.
    /// </summary>
    [Test]
    public async Task Create_UnorderedSelection_ConstructsOnlySelectedModulesInDependencyOrder()
    {
        // Arrange
        var calls = new List<string>();
        ModuleRegistration[] registrations =
        [
            new("workspace", [], () => Make("workspace", calls)),
            new("index", ["workspace"], () => Make("index", calls)),
            new("reviews", ["workspace"], () => throw new InvalidOperationException("Disabled factory ran."))
        ];

        // Act
        IReadOnlyList<IMcpModule> modules = Sut(["index", "workspace"], registrations);

        // Assert
        await Assert.That(calls).IsEquivalentTo(new[] { "workspace", "index" }, CollectionOrdering.Matching);
        await Assert.That(modules.Select(module => module.Id)).IsEquivalentTo(calls, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Treats incorrect built-in order as a composition defect before constructors run.
    /// </summary>
    [Test]
    public async Task Create_DependencyAfterConsumer_RejectsTheRegistrationTable()
    {
        // Arrange
        ModuleRegistration[] registrations =
        [
            new("index", ["workspace"], () => throw new InvalidOperationException("Factory ran.")),
            new("workspace", [], () => throw new InvalidOperationException("Factory ran."))
        ];

        // Act
        Func<IReadOnlyList<IMcpModule>> act = () => Sut(["workspace"], registrations);

        // Assert
        ModuleException error = (await Assert.That(act).ThrowsExactly<ModuleException>())!;

        await Assert.That(error.Code).IsEqualTo("MOD013");
    }

    /// <summary>
    /// Prevents a factory from claiming another feature's identity.
    /// </summary>
    [Test]
    public async Task Create_MismatchedRuntimeIdentity_RejectsTheModule()
    {
        // Arrange

        // Act
        Func<IReadOnlyList<IMcpModule>> act = () => Sut(["workspace"],
            [new("workspace", [], () => new ModuleDouble("other", []))]);

        // Assert
        ModuleException error = (await Assert.That(act).ThrowsExactly<ModuleException>())!;

        await Assert.That(error.Code).IsEqualTo("MOD014");
    }

    /// <summary>
    /// Keeps shutdown cancellation distinct from construction failures.
    /// </summary>
    [Test]
    public async Task Create_CancelledFactory_PropagatesCancellation()
    {
        // Arrange

        // Act
        Func<IReadOnlyList<IMcpModule>> act = () => Sut(["workspace"],
            [new("workspace", [], () => throw new OperationCanceledException())]);

        // Assert
        await Assert.That(act).ThrowsExactly<OperationCanceledException>();
    }

    /// <summary>
    /// Keeps the supported release inventory independent of its configuration parser.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-registration")]
    public async Task BuiltInCatalog_ContainsTheSupportedFeatureIds()
    {
        // Arrange

        // Act
        IEnumerable<string> actual = ModuleCatalog.Registrations(Epic.Testing.NoDatabase.Path).Select(registration => registration.Id);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "workspace", "index", "workspace-catalog", "reviews", "designer", "backlog" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Local planning needs Workspace even when neither Designer nor Index is selected.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-registration")]
    public async Task Create_BacklogAlone_LoadsOnlyWorkspaceAndBacklog()
    {
        // Arrange
        IReadOnlyList<string> selection = ModuleSelection.Parse("backlog");
        IReadOnlyList<ModuleRegistration> registrations = ModuleCatalog.Registrations(NoDatabase.Path);

        // Act
        IReadOnlyList<IMcpModule> modules = Sut(selection, registrations);

        // Assert
        await Assert.That(modules.Select(module => module.Id)).IsEquivalentTo(["workspace", "backlog"], CollectionOrdering.Matching);
    }

    private static IMcpModule Make(string id, List<string> calls)
    {
        calls.Add(id);
        return new ModuleDouble(id, []);
    }
}
