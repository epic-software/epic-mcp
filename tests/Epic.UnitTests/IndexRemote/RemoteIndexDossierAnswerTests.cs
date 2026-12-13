using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, that an operation beyond the first slice uses an answer only when it is about what
/// the request named and holds every value it needs. Another answer to a read is a failure of the storage, and to a
/// write it leaves the outcome unknown.
/// </summary>
public sealed class RemoteIndexDossierAnswerTests
{
    [Test]
    [EpicRequirement("REQ-C15")]
    [MethodDataSource(nameof(ReadsAboutSomethingElse))]
    public async Task Read_AnswerAboutSomethingElse_IsUnavailable(string operation, string answer, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, answer);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message).IsEqualTo("The host answered about something else than this request named, so local Epic does not use the answer.");
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task ReadDossierAsync_AnotherRevisionThanTheOneNamed_IsUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(DossierWire.Read));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Dossiers.ReadDossierAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier, DossierWire.Other,
            cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(4)]
    [Arguments(3)]
    public async Task ReadDossierActivityAsync_RevisionsThatAreNotOlderThanThePlaceAsked_IsUnavailable(int before, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(DossierWire.Activity));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Dossiers.ReadDossierActivityAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier, before,
            cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task ReadDossierActivityAsync_NothingBeforeThePlaceAsked_IsAnEmptyBatch(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(new DossierActivityResult([], null)));
        await using var index = new ConnectedIndex(host);

        // Act
        DossierActivityResult activity = await index.Dossiers.ReadDossierActivityAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier, 1,
            cancellationToken);

        // Assert
        await Assert.That(activity.Revisions).IsEmpty();
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    [MethodDataSource(nameof(WritesAboutSomethingElse))]
    public async Task Write_AnswerAboutSomethingElse_LeavesTheOutcomeUnknownAndIsNotRepeated(string operation, string answer,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, answer);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        IndexCommitUnknownException failure = (await Assert.That(act).ThrowsExactly<IndexCommitUnknownException>())!;
        await Assert.That(failure.Message).Contains("does not know whether it was stored. Repeat it with the same");
        await Assert.That(host.Requests.Count).IsEqualTo(2);
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [MethodDataSource(nameof(ReadsWithAnEmptyPlace))]
    public async Task Read_AnswerWithANullInAList_IsUnavailable(string operation, string answer, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, answer);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message).IsEqualTo("The host gave an answer that local Epic cannot use.");
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [MethodDataSource(nameof(ReadsThatNameNoDocument))]
    public async Task Read_AnswerThatNamesADocumentByATextThatIsNoId_IsUnavailable(string operation, string answer, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, answer);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message).IsEqualTo("The host gave an answer that local Epic cannot use.");
    }

    /// <summary>
    /// A document that the host held already has the filename it got there, which can be another one than the request
    /// names: the same content under the same ID is the same document.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C05")]
    public async Task AdmitDocumentAsync_DocumentThatWasThereUnderAnotherFilename_IsConfirmed(CancellationToken cancellationToken)
    {
        // Arrange
        var held = new AdmitDocumentResult(DossierWire.DocumentEntry with { OriginalFileName = "first-name.md" }, false);
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(held));
        await using var index = new ConnectedIndex(host);

        // Act
        AdmitDocumentResult admitted = await index.Documents.AdmitDocumentAsync(DossierWire.Admit, cancellationToken);

        // Assert
        await Assert.That(admitted).IsEqualTo(held);
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments("text/markdown", 10)]
    [Arguments("application/octet-stream", (10 * 1024 * 1024) + 1)]
    public async Task ReadOriginalAsync_AnotherMediaTypeOrMoreThanADocumentHolds_IsUnavailable(string mediaType, int size,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, new byte[size], mediaType);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, IndexContractOperations.ReadDocumentOriginal, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    /// <summary>
    /// Lists, for each read whose answer can be held to its request, answers about something else.
    /// </summary>
    /// <returns>The name of the operation and the answer.</returns>
    public static IEnumerable<(string Operation, string Answer)> ReadsAboutSomethingElse() =>
    [
        (IndexContractOperations.ReadDossier, DossierWire.Json(DossierWire.Read with { Dossier = DossierWire.Entry with { Id = DossierWire.Other } })),
        (IndexContractOperations.ReadDossierPage, DossierWire.Json(DossierWire.PageRead with { Id = DossierWire.Other })),
        (IndexContractOperations.ReadDossierDraft, DossierWire.Json(DossierWire.Draft with { DossierId = DossierWire.Other })),
        // A draft follows the revision it was read at. A save that follows none of these is refused without a cause.
        (IndexContractOperations.ReadDossierDraft, DossierWire.Json(DossierWire.Draft with { ExpectedRevisionId = null })),
        (IndexContractOperations.ReadDossierDraft, DossierWire.Json(DossierWire.Draft with { ExpectedRevisionId = DossierWire.Other })),
        (IndexContractOperations.ReadDossierDraft,
            DossierWire.Json(DossierWire.Draft with { RevisionId = Guid.Empty, ExpectedRevisionId = Guid.Empty })),
        // A history names no dossier. It must go back, and so must the place it continues from.
        (IndexContractOperations.ReadDossierActivity, DossierWire.Json(new DossierActivityResult(
            [DossierWire.Activity.Revisions[1], DossierWire.Activity.Revisions[0]], null))),
        (IndexContractOperations.ReadDossierActivity, DossierWire.Json(DossierWire.Activity with { NextBeforeSequence = 4 })),
        (IndexContractOperations.ReadDossierActivity, DossierWire.Json(DossierWire.Activity with { NextBeforeSequence = 0 })),
        (IndexContractOperations.ReadDossierActivity, DossierWire.Json(new DossierActivityResult([], 3))),
        // A dossier that is there has at least the revision that made it.
        (IndexContractOperations.ReadDossierActivity, DossierWire.Json(new DossierActivityResult([], null))),
        // A place behind the oldest revision of the batch would skip the revisions between them.
        (IndexContractOperations.ReadDossierActivity, DossierWire.Json(DossierWire.Activity with { NextBeforeSequence = 2 })),
        (IndexContractOperations.ReadDossierActivity, DossierWire.Json(new DossierActivityResult(
            [.. Enumerable.Range(0, DossierActivityResult.MaximumRevisions + 1).Select(static place =>
                new DossierActivityEntry(DossierWire.Other, 100 - place, null, [new("revisionSaved")]))], null)))
    ];

    /// <summary>
    /// Lists, for each write, an answer about something else than the request named.
    /// </summary>
    /// <returns>The name of the operation and the answer.</returns>
    public static IEnumerable<(string Operation, string Answer)> WritesAboutSomethingElse() =>
    [
        (IndexContractOperations.SaveDossier, DossierWire.Json(DossierWire.Entry with { Id = DossierWire.Other })),
        (IndexContractOperations.SaveDossier, DossierWire.Json(DossierWire.Entry with { RevisionId = DossierWire.Other })),
        (IndexContractOperations.UploadDossierSource, DossierWire.Json(DossierWire.Entry with { Id = DossierWire.Other })),
        (IndexContractOperations.UploadDossierSource, DossierWire.Json(DossierWire.Entry with { RevisionId = DossierWire.Other })),
        (IndexContractOperations.AdmitDocument,
            DossierWire.Json(new AdmitDocumentResult(DossierWire.DocumentEntry with { Id = "0123abce" }, true))),
        // Other content under the ID, and a document that was stored now under a name that nobody gave it.
        (IndexContractOperations.AdmitDocument,
            DossierWire.Json(new AdmitDocumentResult(DossierWire.DocumentEntry with { Size = 11 }, false))),
        (IndexContractOperations.AdmitDocument,
            DossierWire.Json(new AdmitDocumentResult(DossierWire.DocumentEntry with { OriginalFileName = "other.md" }, true)))
    ];

    /// <summary>
    /// Lists, for each place of an answer that names a document, that answer with a text there that is no document ID.
    /// </summary>
    /// <returns>The name of the operation and the answer.</returns>
    public static IEnumerable<(string Operation, string Answer)> ReadsThatNameNoDocument()
    {
        static string Named(string answer) => answer.Replace($"\"{DossierWire.Document}\"", "\"../other\"", StringComparison.Ordinal);
        return
        [
            (IndexContractOperations.ReadDossier, Named(DossierWire.Json(DossierWire.Read with { MainPage = DossierWire.PageRead with { Statements = [] } }))),
            (IndexContractOperations.ReadDossierPage, Named(DossierWire.Json(DossierWire.PageRead))),
            (IndexContractOperations.ReadDossierDraft, Named(DossierWire.Json(DossierWire.Draft with { Statements = [] }))),
            (IndexContractOperations.ReadDossierDraft, Named(DossierWire.Json(DossierWire.Draft with { SourceIds = [] })))
        ];
    }

    /// <summary>
    /// Lists, for each list in an answer to a read, that answer with a null in the list.
    /// </summary>
    /// <returns>The name of the operation and the answer.</returns>
    public static IEnumerable<(string Operation, string Answer)> ReadsWithAnEmptyPlace()
    {
        string read = DossierWire.Json(DossierWire.Read);
        string draft = DossierWire.Json(DossierWire.Draft);
        string activity = DossierWire.Json(DossierWire.Activity);
        return
        [
            (IndexContractOperations.ListDossiers, """{"dossiers":[null],"next":null}"""),
            (IndexContractOperations.ReadDossier, WithANull(read, static root => root["subpages"])),
            (IndexContractOperations.ReadDossier, WithANull(read, static root => root["sources"])),
            (IndexContractOperations.ReadDossierPage, WithANull(DossierWire.Json(DossierWire.PageRead), static root => root["statements"])),
            (IndexContractOperations.ReadDossierDraft, WithANull(draft, static root => root["subpages"])),
            (IndexContractOperations.ReadDossierDraft, WithANull(draft, static root => root["sourceIds"])),
            (IndexContractOperations.ReadDossierDraft, WithANull(draft, static root => root["mainPage"]!["embeds"])),
            (IndexContractOperations.ReadDossierDraft, WithANull(draft, static root => root["statements"]![0]!["sources"])),
            (IndexContractOperations.ReadDossierActivity, WithANull(activity, static root => root["revisions"])),
            (IndexContractOperations.ReadDossierActivity, WithANull(activity, static root => root["revisions"]![0]!["changes"]))
        ];
    }

    private static string WithANull(string json, Func<JsonNode, JsonNode?> list)
    {
        JsonNode root = JsonNode.Parse(json)!;
        list(root)!.AsArray().Add(null);
        return root.ToJsonString();
    }
}
