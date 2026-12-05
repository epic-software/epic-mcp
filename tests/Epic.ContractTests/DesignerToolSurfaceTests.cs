using Epic.Modules.Designer;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that every Designer tool declares the surface a model and a client rely on.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class DesignerToolSurfaceTests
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
        var module = new DesignerModule();

        // Act
        IReadOnlyList<string> actual = await ToolSurface.ProblemsAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual).IsEmpty();
    }
}
