using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Pins that a use case binds every unit of work to the workspace of its request and to the account of its actor, so
/// the storage can keep that account on what the write adds.
/// </summary>
public sealed class IndexUnitScopeTests
{
    private const string ShortKey = "research";
    private const string Actor = "reviewer-17";
    private static readonly Guid WorkspaceId = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid FolderId = new("30000000-0000-0000-0000-000000000003");

    private readonly IndexMemoryStorage _storage = new();

    [Test]
    [EpicRequirement("index-upload")]
    public async Task AdmitDocumentAsync_WithAnActor_BindsTheReadAndTheWriteToTheWorkspaceAndTheActor()
    {
        // Arrange
        WithIndexAndFolder();
        var sut = new IndexDocuments(_storage, _storage, new FixedIndexActor(Actor));

        // Act
        await sut.AdmitDocumentAsync(Copy(), CancellationToken.None);

        // Assert
        await Assert.That(_storage.Scopes).IsEquivalentTo(
            new[] { new IndexScope(WorkspaceId, Actor), new IndexScope(WorkspaceId, Actor) }, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task AdmitDocumentAsync_WithoutAnActor_BindsTheReadAndTheWriteToTheWorkspaceAlone()
    {
        // Arrange
        WithIndexAndFolder();
        var sut = new IndexDocuments(_storage, _storage);

        // Act
        await sut.AdmitDocumentAsync(Copy(), CancellationToken.None);

        // Assert
        await Assert.That(_storage.Scopes).IsEquivalentTo(
            new[] { new IndexScope(WorkspaceId, null), new IndexScope(WorkspaceId, null) }, CollectionOrdering.Matching);
    }

    private static AdmitDocumentCommand Copy() => new(new IndexDestination(WorkspaceId, ShortKey), "7k3m9q2d", "Evidence", "Evidence.md",
        null, null, Convert.ToBase64String("Exact\r\nbytes.\n"u8.ToArray()));

    private void WithIndexAndFolder()
    {
        _storage.AddIndex(new(WorkspaceId, ShortKey, "Research", ""));
        _storage.AddFolder(ShortKey, FolderId, "Evidence");
    }
}
