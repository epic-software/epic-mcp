using System.Text.Json;
using Epic.Mcp;

namespace Epic.UnitTests;

/// <summary>
/// Verifies that a large text is returned in bounded parts and that each part says how to read the next.
/// </summary>
[Property("Requirement", "mcp-bounded-reads")]
public sealed class TextWindowTests
{
    private static string Lines(int count, int width) =>
        string.Concat(Enumerable.Range(0, count).Select(index => index.ToString("D4") + new string('x', width - 5) + "\n"));

    /// <summary>
    /// A text that fits in the default limit is returned whole and says nothing about a cut.
    /// </summary>
    [Test]
    public async Task Read_TextWithinTheDefaultLimit_ReturnsItWholeWithoutATruncation()
    {
        // Arrange
        const string text = "# Title\n\nOne paragraph.";

        // Act
        var actual = TextWindow.Read(text);

        // Assert
        await Assert.That(actual.Text).IsEqualTo(text);
        await Assert.That(actual.Offset).IsEqualTo(0);
        await Assert.That(actual.Length).IsEqualTo(text.Length);
        await Assert.That(actual.TotalLength).IsEqualTo(text.Length);
        await Assert.That(actual.NextOffset).IsNull();
        await Assert.That(actual.Truncation).IsNull();
    }

    /// <summary>
    /// A text beyond the limit is cut after a line break and the statement names the offset of the next part.
    /// </summary>
    [Test]
    public async Task Read_TextBeyondTheLimit_EndsAfterALineBreakAndSaysHowToReadOn()
    {
        // Arrange
        string text = Lines(10, 10);

        // Act
        var actual = TextWindow.Read(text, limit: 25);

        // Assert
        await Assert.That(actual.Text).IsEqualTo(text[..20]);
        await Assert.That(actual.NextOffset).IsEqualTo(20);
        await Assert.That(actual.Truncation).IsEqualTo("The text is cut: characters 0 to 20 of 100 are shown. Call again with offset=20 to read the next part.");
    }

    /// <summary>
    /// Reading from each stated next offset returns the whole text, each character once.
    /// </summary>
    /// <param name="limit">The limit every call names.</param>
    [Test]
    [Arguments(1)]
    [Arguments(7)]
    [Arguments(25)]
    [Arguments(64)]
    [Arguments(1000)]
    public async Task Read_FollowingEachNextOffset_ReturnsEveryCharacterOnce(int limit)
    {
        // Arrange
        string text = Lines(9, 10) + "last line without a break \U0001F600 end";
        var parts = new List<string>();

        // Act
        int? offset = 0;
        while (offset is { } next)
        {
            var window = TextWindow.Read(text, next, limit);
            parts.Add(window.Text);
            offset = window.NextOffset;
        }

        // Assert
        await Assert.That(string.Concat(parts)).IsEqualTo(text);
        await Assert.That(parts.Where(part => part.Length == 0)).IsEmpty();
    }

    /// <summary>
    /// A window without a line break in its second half is cut at the limit.
    /// </summary>
    [Test]
    public async Task Read_NoLineBreakInTheSecondHalf_CutsAtTheLimit()
    {
        // Arrange
        string text = "ab\n" + new string('x', 100);

        // Act
        var actual = TextWindow.Read(text, limit: 40);

        // Assert
        await Assert.That(actual.Length).IsEqualTo(40);
        await Assert.That(actual.NextOffset).IsEqualTo(40);
    }

    /// <summary>
    /// A cut never separates the two halves of one character outside the basic plane.
    /// </summary>
    /// <param name="limit">A limit that would end inside the pair.</param>
    /// <param name="expected">The characters returned.</param>
    [Test]
    [Arguments(3, "ab")]
    [Arguments(1, "a")]
    public async Task Read_LimitInsideASurrogatePair_LeavesThePairForTheNextPart(int limit, string expected)
    {
        // Arrange
        const string text = "ab\U0001F600cd";

        // Act
        var actual = TextWindow.Read(text, limit: limit);

        // Assert
        await Assert.That(actual.Text).IsEqualTo(expected);
    }

    /// <summary>
    /// A part that would hold only half a character holds the whole character instead.
    /// </summary>
    /// <param name="offset">An offset at or inside the pair.</param>
    [Test]
    [Arguments(2)]
    [Arguments(3)]
    public async Task Read_SingleCharacterWindowAtASurrogatePair_ReturnsTheWholeCharacter(int offset)
    {
        // Arrange
        const string text = "ab\U0001F600cd";

        // Act
        var actual = TextWindow.Read(text, offset, 1);

        // Assert
        await Assert.That(actual.Text).IsEqualTo("\U0001F600");
        await Assert.That(actual.Offset).IsEqualTo(2);
        await Assert.That(actual.NextOffset).IsEqualTo(4);
    }

    /// <summary>
    /// A limit above the cap returns the cap, so one call never exceeds it.
    /// </summary>
    [Test]
    public async Task Read_LimitAboveTheCap_ReturnsTheCap()
    {
        // Arrange
        var text = new string('x', TextWindow.MaxLimit + 10);

        // Act
        var actual = TextWindow.Read(text, limit: int.MaxValue);

        // Assert
        await Assert.That(actual.Length).IsEqualTo(TextWindow.MaxLimit);
        await Assert.That(actual.NextOffset).IsEqualTo(TextWindow.MaxLimit);
    }

    /// <summary>
    /// A call without a limit returns the default number of characters.
    /// </summary>
    [Test]
    public async Task Read_NoLimit_ReturnsTheDefaultLimit()
    {
        // Arrange
        var text = new string('x', TextWindow.DefaultLimit * 2);

        // Act
        var actual = TextWindow.Read(text);

        // Assert
        await Assert.That(actual.Length).IsEqualTo(TextWindow.DefaultLimit);
    }

    /// <summary>
    /// Bounds outside the range are brought into it, so a read never fails on them.
    /// </summary>
    /// <param name="offset">The offset the call names.</param>
    /// <param name="limit">The limit the call names.</param>
    /// <param name="expected">The characters returned.</param>
    [Test]
    [Arguments(-5, 3, "abc")]
    [Arguments(0, 0, "a")]
    [Arguments(0, -1, "a")]
    [Arguments(4, 10, "ef")]
    public async Task Read_BoundsOutsideTheRange_AreBroughtIntoIt(int offset, int limit, string expected)
    {
        // Arrange
        const string text = "abcdef";

        // Act
        var actual = TextWindow.Read(text, offset, limit);

        // Assert
        await Assert.That(actual.Text).IsEqualTo(expected);
    }

    /// <summary>
    /// An offset at or past the end returns nothing and says so, instead of an empty text without a reason.
    /// </summary>
    /// <param name="offset">An offset at or past the end.</param>
    [Test]
    [Arguments(6)]
    [Arguments(600)]
    public async Task Read_OffsetAtOrPastTheEnd_ReturnsNothingAndSaysWhy(int offset)
    {
        // Arrange
        const string text = "abcdef";

        // Act
        var actual = TextWindow.Read(text, offset);

        // Assert
        await Assert.That(actual.Text).IsEmpty();
        await Assert.That(actual.Offset).IsEqualTo(6);
        await Assert.That(actual.NextOffset).IsNull();
        await Assert.That(actual.Truncation).IsEqualTo("Nothing is shown: offset 6 is at the end of the text, which has 6 characters.");
    }

    /// <summary>
    /// The last part of a text read in parts says nothing follows.
    /// </summary>
    [Test]
    public async Task Read_LastPart_StatesNoNextOffsetAndNoTruncation()
    {
        // Arrange
        const string text = "abcdef";

        // Act
        var actual = TextWindow.Read(text, 4, 10);

        // Assert
        await Assert.That(actual.Offset).IsEqualTo(4);
        await Assert.That(actual.NextOffset).IsNull();
        await Assert.That(actual.Truncation).IsNull();
    }

    /// <summary>
    /// A missing or empty text reads as an empty window.
    /// </summary>
    /// <param name="text">A text without characters.</param>
    [Test]
    [Arguments(null)]
    [Arguments("")]
    public async Task Read_NoText_ReturnsAnEmptyWindow(string? text)
    {
        // Arrange

        // Act
        var actual = TextWindow.Read(text);

        // Assert
        await Assert.That(actual.Text).IsEmpty();
        await Assert.That(actual.TotalLength).IsEqualTo(0);
        await Assert.That(actual.Truncation).IsNull();
    }

    /// <summary>
    /// The record a tool returns next to the text carries the position and the statement, and not the text again.
    /// </summary>
    [Test]
    public async Task Serialize_Window_CarriesThePositionWithoutTheText()
    {
        // Arrange
        var window = TextWindow.Read("abcdef", 2, 2);

        // Act
        string actual = JsonSerializer.Serialize(window, ModuleContract.Json);

        // Assert
        await Assert.That(actual).IsEqualTo("""{"offset":2,"length":2,"totalLength":6,"nextOffset":4,"truncation":""" +
            """ "The text is cut: characters 2 to 4 of 6 are shown. Call again with offset=4 to read the next part."}""".TrimStart());
    }
}
