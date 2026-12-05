using System.Text.RegularExpressions;
using Epic.Mcp;
using Epic.Mcp.Host;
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
        ["workspace-catalog"] = ["workspace"]
    };

    // Tools named before the naming rule existed. Renaming them breaks clients that call them by name, so they are
    // renamed together in one breaking change; until then they are the only exceptions to the rule.
    private static readonly HashSet<string> s_legacyNames = new(StringComparer.Ordinal)
    {
        // Workspace: verb first instead of the module prefix.
        "create_workspace",
        "open_work_item",
        // Reviews: no module prefix, or the prefix of the Workspace app the tools appear in.
        "findings_register",
        "findings_get",
        "findings_query",
        "flags_register",
        "workspace_findings_list",
        "workspace_flag_decide"
    };

    /// <summary>
    /// Each tool of the full composition has a title, a description, a description on every parameter and nested
    /// member, explicit read-only, destructive and open-world annotations and an output schema.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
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
    public async Task Names_FullComposition_FollowTheNamingRule()
    {
        // Arrange
        IReadOnlyList<IMcpModule> modules = Compose();

        // Act
        string[] actual = [.. modules.SelectMany(module => module.Features.Where(feature => feature.Kind == "tool")
                .Where(feature => !s_legacyNames.Contains(feature.Name))
                .SelectMany(feature => NameProblems(module.Id, feature.Name)))
            .Order(StringComparer.Ordinal)];

        // Assert
        await Assert.That(modules.Select(module => module.Id).Order(StringComparer.Ordinal))
            .IsEquivalentTo(s_prefixes.Keys.Order(StringComparer.Ordinal), CollectionOrdering.Matching);
        await Assert.That(actual).IsEmpty();
    }

    /// <summary>
    /// The exceptions to the naming rule are only names that exist and still break it, so the list shrinks as
    /// tools are renamed and cannot hide a new name.
    /// </summary>
    [Test]
    public async Task Names_LegacyExceptions_AreDeclaredAndStillBreakTheRule()
    {
        // Arrange
        var owners = Compose().SelectMany(module => module.Features.Where(feature => feature.Kind == "tool")
            .Select(feature => (feature.Name, module.Id))).ToDictionary(owner => owner.Name, owner => owner.Id, StringComparer.Ordinal);

        // Act
        string[] actual = [.. s_legacyNames.Where(name => !owners.TryGetValue(name, out string? module) || !NameProblems(module, name).Any())
            .Order(StringComparer.Ordinal)];

        // Assert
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

    // Every module the release knows, selected together and attached to the apps they contribute to, as the host does.
    private static IReadOnlyList<IMcpModule> Compose() =>
        ModuleComposition.Create([.. ModuleCatalog.Registrations.Select(registration => registration.Id)], ModuleCatalog.Registrations);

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
