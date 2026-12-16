using System.Text.RegularExpressions;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Composition;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that every Designer tool and prompt declares the surface a model and a client rely on.
/// </summary>
[Property("Boundary", "Contract")]
public sealed partial class DesignerToolSurfaceTests
{
    /// <summary>
    /// Each Designer tool has a title, a description, a description on every parameter and request member,
    /// explicit read-only, destructive and open-world annotations and an output schema.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ProblemsAsync_DesignerModule_ReportsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        DesignerModule module = LocalDesignerModule.Create(Epic.Testing.NoDatabase.Path);

        // Act
        IReadOnlyList<string> actual = await ToolSurface.ProblemsAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    /// <summary>
    /// A host that several people share, without the provider ports, lists the tools that read by address and take
    /// typed requests next to the tools of the models, and each of them declares its surface.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ProblemsAsync_DesignerModuleOfASharedHost_ReportsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var module = new DesignerModule(new DesignerRequests.DesignerKindStorage(Epic.Testing.NoDatabase.Path, Epic.Requests.InstallationKind.Shared));

        // Act
        IReadOnlyList<string> actual = await ToolSurface.ProblemsAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    /// <summary>
    /// The module lists the tools that read by address and take typed requests on both port settings, next to the
    /// tools they replace in a later release.
    /// </summary>
    /// <param name="providers">True for an installation with the provider ports.</param>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ListAsync_DesignerModule_ListsTheToolsOfItsPorts(bool providers, CancellationToken cancellationToken)
    {
        // Arrange
        DesignerModule module = providers
            ? LocalDesignerModule.Create(Epic.Testing.NoDatabase.Path)
            : new(new DesignerRequests.DesignerKindStorage(Epic.Testing.NoDatabase.Path, Epic.Requests.InstallationKind.Shared));
        string[] expected = providers ? [.. s_modelTools, .. s_providerTools] : s_modelTools;

        // Act
        IReadOnlyList<Tool> tools = await ToolSurface.ListAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(tools.Select(tool => tool.Name).Order(StringComparer.Ordinal))
            .IsEquivalentTo(expected.Order(StringComparer.Ordinal), CollectionOrdering.Matching);
    }

    private static readonly string[] s_modelTools =
    [
        "designer_catalog", "designer_read", "designer_change",
        "designer_workspace_list", "designer_domain_list", "designer_domain_read", "designer_domain_save", "designer_concept_save",
        "designer_member_create", "designer_field_save", "designer_field_remove", "designer_relationship_save", "designer_relationship_remove",
        "designer_scenario_list", "designer_scenario_save", "designer_scenario_reorder", "designer_scenario_flow_set", "designer_flow_list",
        "designer_flow_read", "designer_flow_save", "designer_scenario_preview", "designer_scenario_create", "designer_requirement_list",
        "designer_requirement_edit", "designer_requirement_link", "designer_requirement_unlink"
    ];

    private static readonly string[] s_providerTools =
    [
        "designer_provider_list", "designer_provider_register", "designer_git_source_list", "designer_git_source_register",
        "designer_git_source_inspect", "designer_git_code_inspect", "designer_implementation_update_read", "designer_implementation_update_record",
        "designer_implementation_history", "designer_scenario_trace", "designer_requirement_read", "designer_checkout_bind", "designer_work_item_provider_list",
        "designer_scenario_work_item_list", "designer_scenario_work_item_link", "designer_scenario_work_item_unlink",
        "designer_requirement_work_item_link", "designer_requirement_work_item_unlink"
    ];

    /// <summary>
    /// Each Designer prompt is listed with a title, a description and a described argument, and the instructions it
    /// returns name only tools the module declares, so a person who starts a workflow sends the model to real tools.
    /// </summary>
    /// <param name="cancellationToken">Cancels the session when the test run stops.</param>
    [Test]
    public async Task Prompts_DesignerModule_DescribeThemselvesAndNameDeclaredTools(CancellationToken cancellationToken)
    {
        // Arrange
        DesignerModule module = LocalDesignerModule.Create(Epic.Testing.NoDatabase.Path);
        string[] tools = [.. module.Features.Where(feature => feature.Kind == "tool").Select(feature => feature.Name)];
        await using InMemoryMcpSession session = await InMemoryMcpSession.StartAsync(module, _ => { }, cancellationToken);

        // Act
        IList<McpClientPrompt> prompts = await session.Client.ListPromptsAsync(cancellationToken: cancellationToken);

        // Assert
        await Assert.That(prompts.Select(prompt => prompt.Name).Order(StringComparer.Ordinal))
            .IsEquivalentTo(module.Features.Where(feature => feature.Kind == "prompt").Select(feature => feature.Name).Order(StringComparer.Ordinal),
                CollectionOrdering.Matching);
        foreach (Prompt prompt in prompts.Select(prompt => prompt.ProtocolPrompt))
        {
            await Assert.That(prompt.Title).IsNotNull().And.IsNotEmpty();
            await Assert.That(prompt.Description).IsNotNull().And.IsNotEmpty();
            await Assert.That(prompt.Arguments ?? []).IsNotEmpty();
            await Assert.That((prompt.Arguments ?? []).Where(argument => string.IsNullOrWhiteSpace(argument.Description))).IsEmpty();

            var arguments = (prompt.Arguments ?? []).Where(argument => argument.Required == true)
                .ToDictionary(argument => argument.Name, argument => (object?)"Accept an order");
            GetPromptResult result = await session.Client.GetPromptAsync(prompt.Name, arguments, cancellationToken: cancellationToken);
            string text = string.Concat(result.Messages.Select(message => message.Content).OfType<TextContentBlock>().Select(block => block.Text));
            string[] named = [.. ToolName().Matches(text).Select(match => match.Value).Distinct(StringComparer.Ordinal)];
            await Assert.That(named).IsNotEmpty();
            await Assert.That(named.Except(tools, StringComparer.Ordinal)).IsEmpty();
        }
    }

    [GeneratedRegex(@"\bdesigner_[a-z_]+\b")]
    private static partial Regex ToolName();
}
