using System.Text.RegularExpressions;
using Epic.Mcp;

namespace Epic.Labs.Index;

/// <summary>
/// Rejects malformed agent summaries before document admission begins.
/// </summary>
internal static class WorkItemDossierMarkdown
{
    /// <summary>
    /// Derives document metadata only after the submitted structure matches the shared format.
    /// </summary>
    internal static string ReadTitle(string markdown)
    {
        var lines = markdown.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()).ToArray();
        var headings = Headings(lines);
        var templateLines = WorkItemDossierContract.Template.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()).ToArray();
        var templateHeadings = Headings(templateLines);
        const string prefix = "# Dossier: ";
        if (headings.Length != templateHeadings.Length || !headings[0].Text.StartsWith(prefix, StringComparison.Ordinal)
            || !headings.Skip(1).Select(heading => heading.Text).SequenceEqual(templateHeadings.Skip(1).Select(heading => heading.Text))
            || lines.Take(headings[0].Index).Any(line => line.Length > 0))
            throw InvalidFormat();
        var title = headings[0].Text[prefix.Length..].Trim();
        if (title.Length == 0 || title == "<title>" || !Section(lines, headings, 1).Any())
            throw InvalidFormat();
        for (var section = 2; section < headings.Length; section++)
        {
            var rows = Section(lines, headings, section).ToArray();
            var columns = Cells(Section(templateLines, templateHeadings, section).First());
            if (rows.Length < 2 || !Cells(rows[0]).SequenceEqual(columns)
                || Cells(rows[1]).Length != columns.Length || !Cells(rows[1]).All(cell => Regex.IsMatch(cell, "^:?-{3,}:?$"))
                || rows.Skip(2).Any(row => Cells(row).Length != columns.Length))
                throw InvalidFormat();
        }
        return title;
    }

    private static (string Text, int Index)[] Headings(string[] lines) => lines
        .Select((line, index) => (Text: line, Index: index)).Where(line => line.Text.StartsWith('#')).ToArray();

    private static IEnumerable<string> Section(string[] lines, (string Text, int Index)[] headings, int section) =>
        lines[(headings[section].Index + 1)..(section + 1 < headings.Length ? headings[section + 1].Index : lines.Length)]
            .Where(line => line.Length > 0);

    private static string[] Cells(string row)
    {
        if (!row.StartsWith('|') || !row.EndsWith('|'))
            throw InvalidFormat();
        return Regex.Split(row[1..^1], @"(?<!\\)\|").Select(cell => cell.Trim()).ToArray();
    }

    private static ArgumentException InvalidFormat() =>
        new("Use the work item dossier template with its required headings, executive summary and table columns.", "markdown");
}
