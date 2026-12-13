using Epic.Mcp;

namespace Epic.UnitTests;

/// <summary>
/// Verifies the JSON of a result that states one member more than its value has.
/// </summary>
[Property("Requirement", "mcp-tool-results")]
public sealed class ToolResultsMemberTests
{
    private const string Member = "place";

    private sealed record Answer(int Count, string? Note);

    private sealed record Nothing;

    private sealed record Placed(string Place);

    private sealed record Framed(string DataNotice, string Markdown) : IThirdPartyTextResult;

    private sealed record NoticeLast(string Markdown, string DataNotice) : IThirdPartyTextResult;

    /// <summary>
    /// The member stands after the members of the value, and a value without members gets the member alone.
    /// </summary>
    [Test]
    public async Task JsonWith_ObjectValue_StatesTheMemberAfterTheMembersOfTheValue()
    {
        // Arrange
        var value = new Answer(3, null);

        // Act
        string actual = ToolResults.JsonWith(value, Member, "here").GetRawText();
        string alone = ToolResults.JsonWith(new Nothing(), Member, "here").GetRawText();

        // Assert
        await Assert.That(actual).IsEqualTo("""{"count":3,"note":null,"place":"here"}""");
        await Assert.That(alone).IsEqualTo("""{"place":"here"}""");
    }

    /// <summary>
    /// A value whose JSON cannot take the member is a programming error: it is no object, or it has the member already.
    /// </summary>
    [Test]
    public async Task JsonWith_ValueThatCannotTakeTheMember_IsRefused()
    {
        // Arrange
        object?[] values = [null, "text", new[] { 1 }, new Placed("there")];

        // Act
        Action[] acts = [.. values.Select(value => new Action(() => ToolResults.JsonWith(value, Member, "here")))];

        // Assert
        foreach (Action act in acts)
        {
            await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        }
    }

    /// <summary>
    /// A result with third-party text must state its notice, and state it first, also when the result states one member more.
    /// </summary>
    [Test]
    public async Task JsonWith_ThirdPartyTextWithoutALeadingNotice_IsRefused()
    {
        // Arrange
        string notice = ThirdPartyText.Notice("an uploaded document");

        // Act
        Action unframed = () => ToolResults.JsonWith(new Framed(" ", "Text."), Member, "here");
        Action framedLate = () => ToolResults.JsonWith(new NoticeLast("Text.", notice), Member, "here");
        string framed = ToolResults.JsonWith(new Framed(notice, "Text."), Member, "here").EnumerateObject().First().Name;

        // Assert
        await Assert.That(unframed).ThrowsExactly<InvalidOperationException>();
        await Assert.That(framedLate).ThrowsExactly<InvalidOperationException>();
        await Assert.That(framed).IsEqualTo("dataNotice");
    }
}
