using System.Text.Json.Nodes;
using Epic.Mcp.Launch;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.UnitTests.Launch;

/// <summary>
/// Verifies how the host of the app and its view ticket are written into the result of the tool that opens the app.
/// </summary>
public sealed class AppHostViewTests
{
    private const string Origin = "https://epic.test";
    private const string Ticket = "view-ticket_0123456789abcdefghij";

    private static Action<CallToolResult, AppHostAccess> Sut => AppHostView.Attach;

    /// <summary>
    /// The member holds the origin, the ticket and the expiry, and nothing else.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task Attach_Access_WritesTheOriginTheTicketAndTheExpiry()
    {
        // Arrange
        var launch = new CallToolResult();
        var access = new AppHostAccess(Origin, Ticket, new DateTimeOffset(2026, 12, 15, 11, 0, 0, TimeSpan.Zero));

        // Act
        Sut(launch, access);

        // Assert
        await Assert.That(launch.Meta![AppHostView.MetaKey]!.ToJsonString())
            .IsEqualTo("""{"origin":"https://epic.test","ticket":"view-ticket_0123456789abcdefghij","expiresAt":"2026-12-15T11:00:00+00:00"}""");
    }

    /// <summary>
    /// The expiry is written in universal time and to the second, in the form of the moment of the launch answers.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task Attach_ExpiryWithAnOffsetAndAFraction_WritesItInUniversalTimeToTheSecond()
    {
        // Arrange
        var launch = new CallToolResult();
        var access = new AppHostAccess(Origin, Ticket, new DateTimeOffset(2026, 12, 15, 12, 0, 0, 999, TimeSpan.FromHours(1)));

        // Act
        Sut(launch, access);

        // Assert
        await Assert.That(launch.Meta![AppHostView.MetaKey]!["expiresAt"]!.ToJsonString()).IsEqualTo("\"2026-12-15T11:00:00+00:00\"");
    }

    /// <summary>
    /// The member goes into the metadata of the launch and leaves its content as it is, which a client hands to the model.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task Attach_LaunchWithContent_LeavesTheContentAsItIs()
    {
        // Arrange
        var launch = new CallToolResult { Content = [new TextContentBlock { Text = "Epic Index is open." }] };
        var access = new AppHostAccess(Origin, Ticket, new DateTimeOffset(2026, 12, 15, 11, 0, 0, TimeSpan.Zero));

        // Act
        Sut(launch, access);

        // Assert
        await Assert.That(string.Join(" ", launch.Content.OfType<TextContentBlock>().Select(block => block.Text))).IsEqualTo("Epic Index is open.");
    }

    /// <summary>
    /// What the launch already states in its metadata, such as the launch answers, stays next to the member.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task Attach_LaunchWithMetadata_KeepsTheOtherMembers()
    {
        // Arrange
        var launch = new CallToolResult { Meta = new JsonObject { [AppLaunchAnswers.MetaKey] = new JsonObject() } };
        var access = new AppHostAccess(Origin, Ticket, new DateTimeOffset(2026, 12, 15, 11, 0, 0, TimeSpan.Zero));

        // Act
        Sut(launch, access);

        // Assert
        await Assert.That(launch.Meta!.Select(member => member.Key)).IsEquivalentTo([AppLaunchAnswers.MetaKey, AppHostView.MetaKey], CollectionOrdering.Matching);
    }

    /// <summary>
    /// The text form of the access is the name of its type and names no part of the ticket, so an access that reaches a log by mistake gives nothing away.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task ToString_Access_DoesNotNameTheTicket()
    {
        // Arrange
        var access = new AppHostAccess(Origin, Ticket, new DateTimeOffset(2026, 12, 15, 11, 0, 0, TimeSpan.Zero));

        // Act
        string? actual = access.ToString();

        // Assert
        await Assert.That(actual).IsEqualTo("Epic.Mcp.Launch.AppHostAccess");
    }
}
