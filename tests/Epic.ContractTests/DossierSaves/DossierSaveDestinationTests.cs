using System.Text.Json.Nodes;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.DossierSaves;

/// <summary>
/// Verifies what a save is told whose draft does not belong to the place it is sent to: an index that does not exist,
/// a storage without the dossier, and another index than the one that holds it. None of them is a dossier that changed.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class DossierSaveDestinationTests : IDisposable
{
    private const string OtherKey = "other";
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// A draft that expects a revision of a dossier which this storage does not have is not found. The message says the
    /// two ways on, and the second one works: without the expected revision the dossier is made here.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Save_OfADraftThatWasReadFromAnotherStorage_IsNotFoundAndSaysWhatToDo(CancellationToken cancellationToken)
    {
        // Arrange
        await using DossierSaveWorld sut = await DossierSaveWorld.StartAsync(Database, cancellationToken);
        JsonObject draft = sut.Draft();
        draft["expectedRevisionId"] = Guid.NewGuid().ToString("D");

        // Act
        CallToolResult refused = await sut.SaveAsync(draft, cancellationToken);
        draft.Remove("expectedRevisionId");
        CallToolResult saved = await sut.SaveAsync(draft, cancellationToken);

        // Assert
        await Assert.That(DossierSaveWorld.RefusalOf(refused)).IsEqualTo(("NotFound", "Rejected",
            $"This storage has no dossier with the ID {draft["dossierId"]} in this workspace. Save the draft to the storage it was read from, " +
            "or leave out expectedRevisionId to make the dossier here."));
        await Assert.That(saved.IsError is true).IsFalse().Because(DossierSaveWorld.RefusalOf(saved).Message);
    }

    /// <summary>
    /// A draft that is sent to another index than the one that holds the dossier is told so, whether it expects a
    /// revision or not. To leave out the expected revision would not help here, because the ID is in use.
    /// </summary>
    /// <param name="expects">Whether the draft expects the revision that it was read at.</param>
    /// <param name="kind">The kind of the refusal.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(true, "NotFound")]
    [Arguments(false, "Validation")]
    public async Task Save_ToAnotherIndexThanTheOneThatHoldsTheDossier_SaysWhereItIs(bool expects, string kind, CancellationToken cancellationToken)
    {
        // Arrange
        await using DossierSaveWorld sut = await DossierSaveWorld.StartAsync(Database, cancellationToken);
        await sut.Application.Catalogs.CreateIndexAsync(CatalogSeed.Workspace, OtherKey, "Other", "", cancellationToken);
        JsonObject draft = sut.Draft();
        await sut.SaveAsync(draft, cancellationToken);
        string read = draft["revisionId"]!.GetValue<string>();
        draft["revisionId"] = Guid.NewGuid().ToString("D");
        draft["expectedRevisionId"] = expects ? read : null;

        // Act
        CallToolResult refused = await sut.SaveAsync(draft, cancellationToken, OtherKey);

        // Assert
        await Assert.That(DossierSaveWorld.RefusalOf(refused)).IsEqualTo((kind, "Rejected",
            $"The dossier {draft["dossierId"]} is in another index of this workspace. Save the draft to that index, or give it a new dossierId " +
            "and leave out expectedRevisionId to make a dossier here."));
        await Assert.That(await sut.CountAsync(cancellationToken)).IsEqualTo(1);
    }

    /// <summary>
    /// A save to an index that does not exist is told that the index is missing, also when the draft expects a revision.
    /// </summary>
    /// <param name="expects">Whether the draft expects a revision.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Save_ToAnIndexThatDoesNotExist_NamesTheIndexAsWhatIsMissing(bool expects, CancellationToken cancellationToken)
    {
        // Arrange
        await using DossierSaveWorld sut = await DossierSaveWorld.StartAsync(Database, cancellationToken);
        JsonObject draft = sut.Draft();
        draft["expectedRevisionId"] = expects ? Guid.NewGuid().ToString("D") : null;

        // Act
        CallToolResult refused = await sut.SaveAsync(draft, cancellationToken, "absent");

        // Assert
        await Assert.That(DossierSaveWorld.RefusalOf(refused)).IsEqualTo(("NotFound", "Rejected", "Choose an index in this workspace."));
    }
}
