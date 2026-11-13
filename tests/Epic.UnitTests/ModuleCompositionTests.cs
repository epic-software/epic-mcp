using Epic.Mcp;
using Epic.Mcp.Host;
using Xunit;

namespace Epic.UnitTests;

/// <summary>
/// Verifies selection before construction and preserves the single-release lifecycle boundary.
/// </summary>
[Trait("Requirement", "static-composition")]
public sealed class ModuleCompositionTests
{
    /// <summary>
    /// Makes incomplete selection fail before any module constructor runs.
    /// </summary>
    [Theory]
    [InlineData("unknown", "MOD001")]
    [InlineData("reviews", "MOD012")]
    public void Create_InvalidSelection_DoesNotInvokeAnyFactory(string selected, string code)
    {
        var calls = new List<string>();
        ModuleRegistration[] registrations =
        [
            new("workspace", [], () => Make("workspace", calls)),
            new("workspace-catalog", ["workspace"], () => Make("workspace-catalog", calls)),
            new("reviews", ["workspace", "workspace-catalog"], () => Make("reviews", calls))
        ];

        ModuleException error = Assert.Throws<ModuleException>(() => ModuleComposition.Create(["workspace", selected], registrations));

        Assert.Equal(code, error.Code);
        Assert.Empty(calls);
    }

    /// <summary>
    /// Keeps disabled constructors inactive and orders selected dependencies before consumers.
    /// </summary>
    [Fact]
    public void Create_UnorderedSelection_ConstructsOnlySelectedModulesInDependencyOrder()
    {
        var calls = new List<string>();
        ModuleRegistration[] registrations =
        [
            new("workspace", [], () => Make("workspace", calls)),
            new("index", ["workspace"], () => Make("index", calls)),
            new("reviews", ["workspace"], () => throw new InvalidOperationException("Disabled factory ran."))
        ];

        IReadOnlyList<IMcpModule> modules = ModuleComposition.Create(["index", "workspace"], registrations);

        Assert.Equal(new[] { "workspace", "index" }, calls);
        Assert.Equal(calls, modules.Select(module => module.Id));
    }

    /// <summary>
    /// Treats incorrect built-in order as a composition defect before constructors run.
    /// </summary>
    [Fact]
    public void Create_DependencyAfterConsumer_RejectsTheRegistrationTable()
    {
        ModuleRegistration[] registrations =
        [
            new("index", ["workspace"], () => throw new InvalidOperationException("Factory ran.")),
            new("workspace", [], () => throw new InvalidOperationException("Factory ran."))
        ];

        ModuleException error = Assert.Throws<ModuleException>(() => ModuleComposition.Create(["workspace"], registrations));

        Assert.Equal("MOD013", error.Code);
    }

    /// <summary>
    /// Prevents a factory from claiming another feature's identity.
    /// </summary>
    [Fact]
    public void Create_MismatchedRuntimeIdentity_RejectsTheModule()
    {
        ModuleException error = Assert.Throws<ModuleException>(() => ModuleComposition.Create(["workspace"],
            [new("workspace", [], () => new ModuleDouble("other", []))]));

        Assert.Equal("MOD014", error.Code);
    }

    /// <summary>
    /// Keeps shutdown cancellation distinct from construction failures.
    /// </summary>
    [Fact]
    public void Create_CancelledFactory_PropagatesCancellation()
    {
        Assert.Throws<OperationCanceledException>(() => ModuleComposition.Create(["workspace"],
            [new("workspace", [], () => throw new OperationCanceledException())]));
    }

    /// <summary>
    /// Keeps the supported release inventory independent of its configuration parser.
    /// </summary>
    [Fact]
    public void BuiltInCatalog_ContainsTheFiveSupportedFeatureIds()
    {
        Assert.Equal(new[] { "workspace", "domain-driven-design", "index", "workspace-catalog", "reviews" },
            ModuleCatalog.Registrations.Select(registration => registration.Id));
    }

    private static IMcpModule Make(string id, List<string> calls)
    {
        calls.Add(id);
        return new ModuleDouble(id, []);
    }
}
