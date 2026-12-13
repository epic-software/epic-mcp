using System.Text.RegularExpressions;
using Epic.Modules.Designer;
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
        var module = new DesignerModule(Epic.Testing.NoDatabase.Path);

        // Act
        IReadOnlyList<string> actual = await ToolSurface.ProblemsAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    /// <summary>
    /// Each Designer prompt is listed with a title, a description and a described argument, and the instructions it
    /// returns name only tools the module declares, so a person who starts a workflow sends the model to real tools.
    /// </summary>
    /// <param name="cancellationToken">Cancels the session when the test run stops.</param>
    [Test]
    public async Task Prompts_DesignerModule_DescribeThemselvesAndNameDeclaredTools(CancellationToken cancellationToken)
    {
        // Arrange
        var module = new DesignerModule(Epic.Testing.NoDatabase.Path);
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
