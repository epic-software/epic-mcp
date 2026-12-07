using System.ComponentModel;
using System.Reflection;
using Epic.Modules.WorkspaceCatalog;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that every tool of the workspace catalog module declares the surface a model and a client rely on.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class WorkspaceCatalogToolSurfaceTests
{
    /// <summary>
    /// Each catalog tool has a title, a description, a description on every parameter, explicit read-only,
    /// destructive and open-world annotations and an output schema.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ProblemsAsync_WorkspaceCatalogModule_ReportsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var module = new WorkspaceCatalogModule();

        // Act
        IReadOnlyList<string> actual = await ToolSurface.ProblemsAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    /// <summary>
    /// The text a tool in <c>src</c> writes as <c>param</c> documentation on its partial method is copied onto the
    /// parameter by the MCP SDK generator, which is how every module's parameter texts reach the input schema.
    /// </summary>
    [Test]
    public async Task Read_ParameterDocumentation_IsCopiedOntoTheParameter()
    {
        // Arrange
        MethodInfo method = typeof(WorkspaceCatalogModule).Assembly
            .GetType("Epic.Modules.WorkspaceCatalog.WorkspaceCatalogTools", throwOnError: true)!.GetMethod("Read")!;

        // Act
        string? actual = method.GetParameters().Single().GetCustomAttribute<DescriptionAttribute>()?.Description;

        // Assert
        await Assert.That(actual).IsEqualTo("Cancels the catalog reads.");
    }
}
