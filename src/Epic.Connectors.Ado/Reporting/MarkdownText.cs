using System.Text.RegularExpressions;

namespace Epic.Connectors.Ado.Reporting;

/// <summary>
/// Writes text that comes from Azure DevOps into Markdown in a way that it cannot change the structure of the
/// report.
/// </summary>
/// <remarks>
/// The report is evidence for an author who reads its headings and tables. A title with a line break, a body
/// line that starts with a number sign, or a file name with brackets must stay text.
/// </remarks>
internal static partial class MarkdownText
{
    /// <summary>
    /// Writes text for a place that holds one line, such as a heading or a name.
    /// </summary>
    /// <returns>The text on one line, trimmed.</returns>
    internal static string Inline(string value) => LineBreaks().Replace(value, " ").Trim();

    /// <summary>
    /// Writes text for a table cell.
    /// </summary>
    /// <returns>The text on one line, with every vertical bar escaped.</returns>
    internal static string Cell(string value) => Inline(value).Replace("|", "\\|", StringComparison.Ordinal);

    /// <summary>
    /// Writes text for the label of a link.
    /// </summary>
    /// <returns>The text on one line, with every square bracket escaped.</returns>
    internal static string LinkLabel(string value) => Inline(value)
        .Replace("[", "\\[", StringComparison.Ordinal)
        .Replace("]", "\\]", StringComparison.Ordinal);

    /// <summary>
    /// Writes an address for the target of a link.
    /// </summary>
    /// <returns>The absolute address, with every parenthesis percent-encoded.</returns>
    internal static string LinkTarget(Uri address) => address.AbsoluteUri
        .Replace("(", "%28", StringComparison.Ordinal)
        .Replace(")", "%29", StringComparison.Ordinal);

    /// <summary>
    /// Writes text that may span lines, such as a description or a comment.
    /// </summary>
    /// <returns>
    /// The text with a backslash in front of every line that would open a heading or underline the line above
    /// it as one.
    /// </returns>
    internal static string Block(string value) => HeadingLine().Replace(value, "$1\\$2");

    [GeneratedRegex(@"[\r\n]+")]
    private static partial Regex LineBreaks();

    /// <summary>
    /// A line that starts with a number sign, or that consists of equals signs or hyphens only.
    /// </summary>
    [GeneratedRegex(@"^([ \t]{0,3})(#|=+[ \t]*$|-+[ \t]*$)", RegexOptions.Multiline)]
    private static partial Regex HeadingLine();
}
