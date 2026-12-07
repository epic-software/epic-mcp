using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;

namespace Epic.Mcp;

/// <summary>
/// Returns one bounded part of a large text and says how to read the next part.
/// </summary>
/// <remarks>
/// <para>
/// The unit is the character, one UTF-16 code unit of the text, for every tool. A character window has an exact
/// size, where a line window would still need a second cap for one very long line. A window that is followed by
/// more text ends after a line break when its second half holds one, and never between the two halves of a
/// surrogate pair, so the returned length can be shorter than the limit. A caller reads on from
/// <see cref="NextOffset"/> and never has to compute a position itself.
/// </para>
/// <para>
/// A tool declares the two parameters with the shared bounds and wording, for example
/// <c>[Description(TextWindow.OffsetDescription)] [Range(0, int.MaxValue)] int offset = 0</c> and
/// <c>[Description(TextWindow.LimitDescription)] [Range(1, TextWindow.MaxLimit)] int limit = Epic.Mcp.TextWindow.DefaultLimit</c>,
/// returns <see cref="Text"/> under its own member name and this record next to it. <see cref="Text"/> is not
/// serialized with the record, so the text is not sent twice.
/// </para>
/// <para>
/// The default value names the constant with its namespace, because the MCP SDK generator copies the default
/// of a parameter of a <c>partial</c> tool method as written into a file that has no <c>using</c> directives.
/// </para>
/// </remarks>
public sealed record TextWindow
{
    /// <summary>
    /// The number of characters a call returns when it names no limit, about five thousand tokens.
    /// </summary>
    public const int DefaultLimit = 20_000;

    /// <summary>
    /// The size cap: the most characters one call returns whatever limit it names.
    /// </summary>
    public const int MaxLimit = 50_000;

    /// <summary>
    /// Describes the offset parameter to a caller in the same words for every tool.
    /// </summary>
    public const string OffsetDescription =
        "Character position to start reading at. 0 is the start of the text. To read on, pass the nextOffset of the previous result.";

    /// <summary>
    /// Describes the limit parameter to a caller in the same words for every tool.
    /// </summary>
    public const string LimitDescription =
        "Maximum number of characters to return, from 1 to 50000. The default is 20000.";

    private TextWindow(string text, int offset, int totalLength)
    {
        Text = text;
        Offset = offset;
        Length = text.Length;
        TotalLength = totalLength;
        int end = offset + text.Length;
        NextOffset = end < totalLength ? end : null;
        Truncation = Describe(offset, end, totalLength);
    }

    /// <summary>
    /// Holds the characters of this window. A tool returns them under its own member name.
    /// </summary>
    [JsonIgnore]
    public string Text { get; }

    /// <summary>
    /// States the character position this window starts at.
    /// </summary>
    [Description("Character position this part starts at.")]
    public int Offset { get; }

    /// <summary>
    /// States how many characters this window holds.
    /// </summary>
    [Description("Number of characters in this part.")]
    public int Length { get; }

    /// <summary>
    /// States how many characters the whole text has.
    /// </summary>
    [Description("Number of characters in the whole text.")]
    public int TotalLength { get; }

    /// <summary>
    /// Names the offset that reads the next part, or null when this window reaches the end of the text.
    /// </summary>
    [Description("Offset that reads the next part; null when this part reaches the end of the text.")]
    public int? NextOffset { get; }

    /// <summary>
    /// Says in words that the text is cut and how to read on, or null when the window holds the text to its end.
    /// </summary>
    [Description("Says that the text is cut and how to read the next part; null when nothing follows this part.")]
    public string? Truncation { get; }

    /// <summary>
    /// Takes the window a call asks for out of a text.
    /// </summary>
    /// <param name="text">The whole text; null reads as empty.</param>
    /// <param name="offset">Character position to start at. A negative value reads from the start.</param>
    /// <param name="limit">
    /// Most characters to return. A value below 1 returns one character and a value above <see cref="MaxLimit"/>
    /// returns that many, so a call never fails on its bounds and never exceeds the cap.
    /// </param>
    /// <returns>The window with its position, the total length and the statement that tells how to read on.</returns>
    public static TextWindow Read(string? text, int offset = 0, int limit = DefaultLimit)
    {
        text ??= "";
        int start = Math.Clamp(offset, 0, text.Length);
        if (start > 0 && start < text.Length && char.IsLowSurrogate(text[start]) && char.IsHighSurrogate(text[start - 1]))
        {
            // An offset inside a surrogate pair reads the whole character.
            start--;
        }

        int size = Math.Clamp(limit, 1, MaxLimit);
        int end = (int)Math.Min((long)start + size, text.Length);
        if (end < text.Length)
        {
            int lineBreak = text.LastIndexOf('\n', end - 1, end - start);
            if (lineBreak >= start + ((end - start) / 2))
            {
                end = lineBreak + 1;
            }
            else if (char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
            {
                // Keep the pair whole: leave it for the next part, or take both halves when it is all there is.
                end += end - start > 1 ? -1 : 1;
            }
        }

        return new(text[start..end], start, text.Length);
    }

    private static string? Describe(int offset, int end, int totalLength)
    {
        if (end < totalLength)
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"The text is cut: characters {offset} to {end} of {totalLength} are shown. Call again with offset={end} to read the next part.");
        }

        return offset >= totalLength && totalLength > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Nothing is shown: offset {offset} is at the end of the text, which has {totalLength} characters.")
            : null;
    }
}
