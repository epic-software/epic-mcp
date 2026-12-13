using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.DossierSaves;

/// <summary>
/// Verifies over the wire that a draft with a date that nothing can read is refused with the member, the form that is
/// meant and a stated outcome, and not as a call that failed for an unknown reason.
/// </summary>
[Property("Boundary", "Contract")]
[Property("Requirement", "mcp-argument-errors")]
public sealed class DossierSaveDateTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The save is refused before the tool runs, and nothing is stored.
    /// </summary>
    /// <param name="member">The member of the source that holds the date.</param>
    /// <param name="value">The date as JSON.</param>
    /// <param name="expected">What the caller is told.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments("retrievedAt", "null", "'draft.statements[0].sources[0].retrievedAt' must be a date and time with an offset such as 2026-12-01T09:30:00+01:00, not null.")]
    [Arguments("retrievedAt", "\"2026-12-01T09:30:00\"", "'draft.statements[0].sources[0].retrievedAt' must be a date and time with an offset such as 2026-12-01T09:30:00+01:00; got a string that is not a date and time with an offset.")]
    [Arguments("publishedOn", "\"December\"", "'draft.statements[0].sources[0].publishedOn' must be a date such as 2026-12-01; got a string that is not a date.")]
    public async Task Save_WithADateThatCannotBeRead_IsRejectedWithTheMemberAndTheForm(string member, string value, string expected,
        CancellationToken cancellationToken)
    {
        // Arrange
        await using DossierSaveWorld sut = await DossierSaveWorld.StartAsync(Path.Combine(_directory.Path, "epic.db"), cancellationToken);
        JsonObject draft = sut.Draft();
        draft["statements"]![0]!["sources"]![0]![member] = JsonNode.Parse(value);

        // Act
        CallToolResult refused = await sut.SaveAsync(draft, cancellationToken);

        // Assert
        await Assert.That(DossierSaveWorld.RefusalOf(refused)).IsEqualTo(("Validation", "Rejected",
            $"Invalid arguments for 'index_dossier_save'. {expected} Correct the arguments and call the tool again."));
        await Assert.That(await sut.CountAsync(cancellationToken)).IsEqualTo(0);
    }
}
