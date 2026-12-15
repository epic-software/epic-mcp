using System.Text.RegularExpressions;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Verifies the tool surface of every module composed together as the host composes them: what each tool declares,
/// how tools are named and which tools a client without the app view is offered.
/// </summary>
/// <remarks>
/// Each module also has its own surface test. This one adds what only the composition shows: a name two modules
/// share, a name outside its module's prefixes, and the list a client without MCP Apps support receives.
/// </remarks>
[Property("Boundary", "Contract")]
public sealed partial class CompositionToolSurfaceTests
{
    private const int MaxNameLength = 64;

    // The first segment of a tool name says which module owns the tool, so a model reading a long list can tell
    // the modules apart. A module that also serves another area's tools names them after that area.
    private static readonly IReadOnlyDictionary<string, string[]> s_prefixes = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["workspace"] = ["workspace", "epic", "repository", "settings"],
        ["reviews"] = ["reviews"],
        ["index"] = ["index"],
        ["designer"] = ["designer"],
        ["backlog"] = ["backlog"],
        ["workspace-catalog"] = ["workspace"]
    };

    /// <summary>
    /// Each tool of the full composition has a title, a description, a description on every parameter and nested
    /// member, explicit read-only, destructive and open-world annotations and an output schema.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    [EpicRequirement("backlog-module-selection")]
    public async Task Problems_FullComposition_ReportsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        IReadOnlyList<IMcpModule> modules = Compose();

        // Act
        IReadOnlyList<Tool> tools = await ToolSurface.ListAsync(modules, apps: true, cancellationToken);
        IReadOnlyList<string> actual = ToolSurface.Problems(tools);

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    /// <summary>
    /// Every listed tool is declared by exactly one module and no two tools share a name, so a call reaches the
    /// tool its caller means.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    [EpicRequirement("backlog-module-selection")]
    public async Task ListAsync_FullComposition_ListsEveryToolOnceUnderItsOwnName(CancellationToken cancellationToken)
    {
        // Arrange
        IReadOnlyList<IMcpModule> modules = Compose();
        string[] declared = [.. modules.SelectMany(module => module.Features).Where(feature => feature.Kind == "tool").Select(feature => feature.Name)];

        // Act
        IReadOnlyList<Tool> tools = await ToolSurface.ListAsync(modules, apps: true, cancellationToken);
        string[] listed = [.. tools.Select(tool => tool.Name)];

        // Assert
        await Assert.That(Duplicates(listed)).IsEmpty();
        await Assert.That(Duplicates(declared)).IsEmpty();
        await Assert.That(listed.Order(StringComparer.Ordinal)).IsEquivalentTo(declared.Order(StringComparer.Ordinal), CollectionOrdering.Matching);
    }

    /// <summary>
    /// Every tool name is lower snake case, at most 64 characters long, and starts with a prefix of the module that
    /// declares it.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-module-selection")]
    public async Task Names_FullComposition_FollowTheNamingRule()
    {
        // Arrange
        IReadOnlyList<IMcpModule> modules = Compose();

        // Act
        string[] actual = [.. modules.SelectMany(module => module.Features.Where(feature => feature.Kind == "tool")
                .SelectMany(feature => NameProblems(module.Id, feature.Name)))
            .Order(StringComparer.Ordinal)];

        // Assert
        await Assert.That(modules.Select(module => module.Id).Order(StringComparer.Ordinal))
            .IsEquivalentTo(s_prefixes.Keys.Order(StringComparer.Ordinal), CollectionOrdering.Matching);
        await Assert.That(actual).IsEmpty();
    }

    /// <summary>
    /// A client that did not declare MCP Apps support is offered every tool of the composition except the ones
    /// declared for the app view alone.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listings when the test run stops.</param>
    [Test, Property("Requirement", "mcp-app-only-tools")]
    public async Task ListAsync_FullCompositionToClientWithoutApps_OmitsEveryAppOnlyTool(CancellationToken cancellationToken)
    {
        // Arrange
        IReadOnlyList<IMcpModule> modules = Compose();
        IReadOnlyList<Tool> withApps = await ToolSurface.ListAsync(modules, apps: true, cancellationToken);
        string[] appOnly = [.. withApps.Where(AppToolVisibility.IsAppOnly).Select(tool => tool.Name)];

        // Act
        IReadOnlyList<Tool> actual = await ToolSurface.ListAsync(Compose(), apps: false, cancellationToken);

        // Assert
        await Assert.That(appOnly).IsNotEmpty();
        await Assert.That(actual.Where(AppToolVisibility.IsAppOnly).Select(tool => tool.Name)).IsEmpty();
        await Assert.That(actual.Select(tool => tool.Name).Order(StringComparer.Ordinal))
            .IsEquivalentTo(withApps.Select(tool => tool.Name).Except(appOnly, StringComparer.Ordinal).Order(StringComparer.Ordinal), CollectionOrdering.Matching);
    }

    /// <summary>
    /// Two servers of the same composition list the same tools in the same order, so a client that keeps a list
    /// meets no change where there is none.
    /// </summary>
    /// <remarks>
    /// The SDK lists tools in the order they were added. This holds that Epic adds them in one order. Both servers
    /// run in this process, so the test does not show that another process lists them in that order too.
    /// </remarks>
    /// <param name="apps">True to list as a client that declares MCP Apps support.</param>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ListAsync_TwoServersOfTheSameComposition_ListTheSameNamesInTheSameOrder(bool apps, CancellationToken cancellationToken)
    {
        // Act
        IReadOnlyList<Tool> first = await ToolSurface.ListAsync(Compose(), apps, cancellationToken);
        IReadOnlyList<Tool> second = await ToolSurface.ListAsync(Compose(), apps, cancellationToken);

        // Assert
        await Assert.That(first).IsNotEmpty();
        await Assert.That(string.Join('\n', second.Select(tool => tool.Name))).IsEqualTo(string.Join('\n', first.Select(tool => tool.Name)));
    }

    // Every module the release knows, selected together and attached to the apps they contribute to, as the host does.
    private static IReadOnlyList<IMcpModule> Compose() =>
        ModuleComposition.Create([.. ModuleCatalog.Registrations(Epic.Testing.NoDatabase.Path).Select(registration => registration.Id)], ModuleCatalog.Registrations(Epic.Testing.NoDatabase.Path));

    private static string[] Duplicates(IEnumerable<string> names) =>
        [.. names.GroupBy(name => name, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).Order(StringComparer.Ordinal)];

    private static IEnumerable<string> NameProblems(string module, string name)
    {
        if (!SnakeCase().IsMatch(name))
        {
            yield return $"{name}: not lower snake case.";
        }

        if (name.Length > MaxNameLength)
        {
            yield return $"{name}: longer than {MaxNameLength} characters.";
        }

        if (!s_prefixes.TryGetValue(module, out string[]? prefixes) || !prefixes.Contains(name.Split('_')[0], StringComparer.Ordinal))
        {
            yield return $"{name}: does not start with a prefix of module '{module}'.";
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9]*(_[a-z0-9]+)*$")]
    private static partial Regex SnakeCase();
}
