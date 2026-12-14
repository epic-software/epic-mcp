using Epic.Index;
using Epic.Index.Domain;
using Epic.Testing;

namespace Epic.ContractTests.Pairing;

/// <summary>
/// Keeps the pairing fixture's admission rules aligned with the storage that it stands in for.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class InMemoryPlaceTests
{
    /// <summary>
    /// A retry uses the retained ID and content even if the requested folder no longer exists.
    /// </summary>
    /// <param name="cancellationToken">Cancels the admissions when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C14")]
    public async Task AdmitDocument_RetryInMissingFolder_AnswersByIdAndContent(CancellationToken cancellationToken)
    {
        // Arrange
        InMemoryPlace place = new PairedPlaces().Host;
        place.HasFolder(PairedPlaces.Index, "Sources");
        var command = new AdmitDocumentCommand(PairedPlaces.Index, "7k3m9q2d", "Sources", "Evidence.md", null, null,
            Convert.ToBase64String(PairedPlaces.Bytes("Original")));
        AdmitDocumentResult first = await place.AdmitDocumentAsync(command, cancellationToken);
        AdmitDocumentCommand retry = command with { Folder = "Absent folder" };

        // Act
        AdmitDocumentResult replay = await place.AdmitDocumentAsync(retry, cancellationToken);
        Func<Task> conflict = () => place.AdmitDocumentAsync(retry with
        {
            ContentBase64 = Convert.ToBase64String(PairedPlaces.Bytes("Different"))
        }, cancellationToken);

        // Assert
        await Assert.That(replay.Created).IsFalse();
        await Assert.That(replay.Document).IsEqualTo(first.Document);
        await Assert.That(conflict).ThrowsExactly<IndexConflictException>();
    }
}
