using System.Text.Json;
using Epic.Modules.Index.Pairing;
using Epic.Modules.Index.Publishing;
using Epic.Testing;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Covers the text of a preview for a large publish and for what goes to the host along with a document.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class PublishPreviewTextTests
{
    /// <summary>
    /// A client can cut a long result off. The plan comes before the lists, and a list names a bounded number of things
    /// and counts the rest.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C15")]
    [EpicRequirement("REQ-C27")]
    public async Task Write_MoreThingsThanAListNames_KeepsTheNoticeAndPlanInFrontAndCountsTheRest()
    {
        // Arrange
        PublishPlan plan = TransferSamples.Plan(
            [.. Enumerable.Range(0, PublishPreviewText.MaxThings + 7).Select(number => TransferSamples.OfDocument(id: $"a{number:D7}"))],
            [.. Enumerable.Range(0, PublishPreviewText.MaxThings + 2).Select(number => TransferSamples.LeftDocument with { Id = $"b{number:D7}" })]);

        // Act
        var preview = JsonElement.Parse(PublishPreviewText.Write(plan));

        // Assert
        string[] members = [.. preview.EnumerateObject().Select(member => member.Name)];
        await Assert.That(members).IsEquivalentTo(
            new[] { "dataNotice", "address", "difference", "plan", "next", "wouldSend", "moreToSend", "wouldLeave", "moreToLeave" }, CollectionOrdering.Matching);
        await Assert.That((preview.GetProperty("wouldSend").GetArrayLength(), preview.GetProperty("moreToSend").GetInt32())).IsEqualTo((PublishPreviewText.MaxThings, 7));
        await Assert.That((preview.GetProperty("wouldLeave").GetArrayLength(), preview.GetProperty("moreToLeave").GetInt32())).IsEqualTo((PublishPreviewText.MaxThings, 2));
        await Assert.That(preview.GetProperty("difference").GetString()).IsEqualTo("Would send 107 documents. Would leave 102 documents.");
    }

    /// <summary>
    /// A long description is shown by its start in one line, and is not cut in the middle of a character.
    /// </summary>
    [Test]
    public async Task Write_ADocumentWithALongDescription_ShowsItsStartInOneLine()
    {
        // Arrange
        string start = new('d', PublishPreviewText.MaxDescription - 1);
        PublishPlan sample = TransferSamples.Plan();
        PublishPlan plan = sample with
        {
            Comparison = sample.Comparison with
            {
                Things =
                [
                    new(PairedKind.Document, TransferSamples.Document, "adr-0042.md", PairedState.OnlyLocal, Folder: "Decisions")
                    {
                        Details = new("Gateway timeouts", $"{start[..10]}\n{start[10..^1]}\U0001F600 and more")
                    }
                ]
            }
        };

        // Act
        var preview = JsonElement.Parse(PublishPreviewText.Write(plan));

        // Assert
        JsonElement document = preview.GetProperty("wouldSend").EnumerateArray().Single(thing => thing.GetProperty("kind").GetString() == "document");
        await Assert.That(document.GetProperty("title").GetString()).IsEqualTo("Gateway timeouts");
        await Assert.That(document.GetProperty("description").GetString()).IsEqualTo($"{start[..10]} {start[10..^1]}…");
    }
}
