using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.DossierSaves;

/// <summary>
/// Verifies that a save that is refused for a citation names what to correct: the statement by its ID in the draft and
/// the document by its ID. A draft can hold hundreds of statements.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class DossierSaveCitationTests : IDisposable
{
    private const string Absent = "0000000z";
    private readonly TemporaryDirectory _directory = new();

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// Of two statements that quote one document, the one whose passage is not in the document is named.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Save_WithAPassageThatTheDocumentDoesNotHold_NamesTheStatementAndTheDocument(CancellationToken cancellationToken)
    {
        // Arrange
        await using DossierSaveWorld sut = await DossierSaveWorld.StartAsync(Path.Combine(_directory.Path, "epic.db"), cancellationToken);
        JsonObject draft = sut.Draft();
        JsonObject wrong = draft["statements"]![0]!.DeepClone().AsObject();
        string wrongId = Guid.NewGuid().ToString("D");
        string wrongRevision = Guid.NewGuid().ToString("D");
        wrong["id"] = wrongId;
        wrong["revisionId"] = wrongRevision;
        wrong["sources"]![0]!["exactPassage"] = "A passage that the document does not hold.";
        draft["statements"]!.AsArray().Add(wrong);
        draft["mainPage"]!["embeds"]!.AsArray().Add(new JsonObject { ["statementRevisionId"] = wrongRevision, ["offset"] = 4 });

        // Act
        CallToolResult refused = await sut.SaveAsync(draft, cancellationToken);

        // Assert
        await Assert.That(DossierSaveWorld.RefusalOf(refused)).IsEqualTo(("Validation", "Rejected",
            $"Statement {wrongId} quotes a passage that document {sut.DocumentId} does not hold. " +
            "Quote the text of the document exactly, with its spaces and line endings."));
        await Assert.That(await sut.CountAsync(cancellationToken)).IsEqualTo(0);
    }

    /// <summary>
    /// A statement that cites a document which the index does not hold is named with that document.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Save_WithACitationOfAnAbsentDocument_NamesTheStatementAndTheDocument(CancellationToken cancellationToken)
    {
        // Arrange
        await using DossierSaveWorld sut = await DossierSaveWorld.StartAsync(Path.Combine(_directory.Path, "epic.db"), cancellationToken);
        JsonObject draft = sut.Draft();
        draft["sourceIds"]!.AsArray().Add(Absent);
        draft["statements"]![0]!["sources"]![0]!["documentId"] = Absent;

        // Act
        CallToolResult refused = await sut.SaveAsync(draft, cancellationToken);

        // Assert
        await Assert.That(DossierSaveWorld.RefusalOf(refused).Message)
            .IsEqualTo($"Statement {draft["statements"]![0]!["id"]} cites document {Absent}, which is unavailable in this index.");
    }

    /// <summary>
    /// An attached document that the index does not hold is named, also when no statement cites it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Save_WithAnAttachedDocumentThatIsAbsent_NamesTheDocument(CancellationToken cancellationToken)
    {
        // Arrange
        await using DossierSaveWorld sut = await DossierSaveWorld.StartAsync(Path.Combine(_directory.Path, "epic.db"), cancellationToken);
        JsonObject draft = sut.Draft();
        draft["sourceIds"]!.AsArray().Add(Absent);

        // Act
        CallToolResult refused = await sut.SaveAsync(draft, cancellationToken);

        // Assert
        await Assert.That(DossierSaveWorld.RefusalOf(refused)).IsEqualTo(("Validation", "Rejected",
            $"This index has no document {Absent}. The sourceIds of a dossier name documents of its own index."));
        await Assert.That(await sut.CountAsync(cancellationToken)).IsEqualTo(0);
    }
}
