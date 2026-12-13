using Epic.Modules.Reviews;
using Epic.Modules.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that every tool of the Reviews module declares the surface a model and a client rely on.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ReviewsToolSurfaceTests
{
    /// <summary>
    /// Each Reviews tool, including the ones Reviews attaches to the Workspace app, has a title, a description, a
    /// description on every parameter and nested member, explicit read-only, destructive and open-world
    /// annotations and an output schema.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ProblemsAsync_ReviewsModule_ReportsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var module = new ReviewsModule(Epic.Testing.NoDatabase.Path);
        module.AttachToApp(WorkspaceModule.AppUri);

        // Act
        IReadOnlyList<string> actual = await ToolSurface.ProblemsAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual).IsEmpty();
    }
}
