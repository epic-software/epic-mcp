using Epic.Modules.Index;
using Epic.Modules.Index.Composition;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that every tool of the Index module declares the surface a model and a client rely on.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexToolSurfaceTests
{
    /// <summary>
    /// Each Index tool has a title, a description, a description on every parameter and request member, explicit
    /// read-only, destructive and open-world annotations and an output schema.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ProblemsAsync_IndexModule_ReportsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        IndexModule module = LocalIndexModule.Create(Epic.Testing.NoDatabase.Path);

        // Act
        IReadOnlyList<string> actual = await ToolSurface.ProblemsAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual).IsEmpty();
    }
}
