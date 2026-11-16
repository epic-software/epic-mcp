using System.Net;
using System.Text.RegularExpressions;

namespace Epic.Connectors.Ado.Reporting;

/// <summary>
/// Turns a field value that Azure DevOps stores as HTML into plain text.
/// </summary>
internal static partial class HtmlText
{
    /// <summary>
    /// Reads a value as plain text: one line per block, a hyphen per list item, entities decoded.
    /// </summary>
    /// <param name="value">The value as stored, HTML or plain text.</param>
    /// <returns>
    /// The text with <c>\n</c> line breaks, without trailing spaces, with at most one blank line in a row and
    /// trimmed. A value without HTML tags keeps its angle brackets.
    /// </returns>
    internal static string ToPlainText(string value)
    {
        string text = value.Replace("\r", string.Empty, StringComparison.Ordinal);
        if (Markup().IsMatch(text))
        {
            text = BlockEnd().Replace(text, "\n");
            text = ListItem().Replace(text, "- ");
            text = Tag().Replace(text, string.Empty);
        }

        text = WebUtility.HtmlDecode(text).Replace(' ', ' ');
        text = TrailingSpace().Replace(text, string.Empty);
        return BlankLines().Replace(text, "\n\n").Trim();
    }

    /// <summary>
    /// A closing tag or a line break, which tells HTML from plain text that happens to contain angle brackets.
    /// </summary>
    [GeneratedRegex(@"</[a-z][a-z0-9]*\s*>|<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex Markup();

    [GeneratedRegex(@"<br\s*/?>|</(p|div|li|tr|h[1-6])>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();

    [GeneratedRegex(@"<li[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItem();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"[ \t]+(?=\n)")]
    private static partial Regex TrailingSpace();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLines();
}
