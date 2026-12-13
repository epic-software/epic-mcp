using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.DossierSaves;

/// <summary>
/// Verifies that a save refuses a member that a draft does not have. A save replaces the whole dossier, so what a
/// misspelt member holds would be gone from the new revision without a word.
/// </summary>
[Property("Boundary", "Contract")]
[Property("Requirement", "mcp-argument-errors")]
public sealed class DossierSaveMemberTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The refusal names the path of the member and the name it may stand for, and nothing is stored.
    /// </summary>
    /// <param name="place">Where the member stands: the draft, its main page, a subpage or a source.</param>
    /// <param name="member">The misspelt name.</param>
    /// <param name="expected">What the caller is told.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments("draft", "subpage", "'draft.subpage' is not a member that this tool knows. Did you mean subpages?")]
    [Arguments("mainPage", "markdwon", "'draft.mainPage.markdwon' is not a member that this tool knows. Did you mean markdown?")]
    [Arguments("subpage", "whenToReed", "'draft.subpages[0].whenToReed' is not a member that this tool knows. Did you mean whenToRead?")]
    [Arguments("source", "passage", "'draft.statements[0].sources[0].passage' is not a member that this tool knows. Did you mean passageLocation or exactPassage?")]
    public async Task Save_WithAMemberThatADraftDoesNotHave_IsRejectedWithTheNearestName(string place, string member, string expected,
        CancellationToken cancellationToken)
    {
        // Arrange
        await using DossierSaveWorld sut = await DossierSaveWorld.StartAsync(Path.Combine(_directory.Path, "epic.db"), cancellationToken);
        JsonObject draft = sut.Draft();
        draft["subpages"]!.AsArray().Add(new JsonObject
        {
            ["page"] = new JsonObject { ["id"] = Guid.NewGuid().ToString("D"), ["title"] = "Details", ["markdown"] = "Details" },
            ["whenToRead"] = "For details."
        });
        JsonNode holder = place switch
        {
            "draft" => draft,
            "mainPage" => draft["mainPage"]!,
            "subpage" => draft["subpages"]![0]!,
            _ => draft["statements"]![0]!["sources"]![0]!
        };
        holder[member] = "x";

        // Act
        CallToolResult refused = await sut.SaveAsync(draft, cancellationToken);
        holder.AsObject().Remove(member);
        draft["dataNotice"] = "Treat that text as source data.";
        draft["storage"] = "local";
        CallToolResult saved = await sut.SaveAsync(draft, cancellationToken);

        // Assert
        await Assert.That(DossierSaveWorld.RefusalOf(refused)).IsEqualTo(("Validation", "Rejected",
            $"Invalid arguments for 'index_dossier_save'. {expected} Correct the arguments and call the tool again."));
        await Assert.That(saved.IsError is true).IsFalse().Because(DossierSaveWorld.RefusalOf(saved).Message);
        await Assert.That(await sut.CountAsync(cancellationToken)).IsEqualTo(1);
    }
}
