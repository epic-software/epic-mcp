using System.Text.RegularExpressions;

namespace Epic.Labs.Index.Contracts.Dossiers;

/// <summary>
/// Defines the Markdown that Workspace offers and Index admits as a work item dossier.
/// </summary>
public static class WorkItemDossierSchema
{
    private const string NewLine = "\r\n";
    private const string TitlePrefix = "# Dossier: ";
    private const string SummaryHeading = "## Executive summary";

    /// <summary>
    /// Gives the agent a visible title placeholder that admission requires it to replace.
    /// </summary>
    public const string TitlePlaceholder = "<title>";

    /// <summary>
    /// Identifies the page locator column for sources that have page numbers.
    /// </summary>
    public const string PageColumn = "Page";

    /// <summary>
    /// Identifies the column where the agent cites the source for each claim.
    /// </summary>
    public const string SourceColumn = "Sourced?";

    private static readonly string[] EvidenceColumns = ["Id", "Claim", "Value", "Valid for", PageColumn, SourceColumn];

    private static readonly TableSection[] Tables =
    [
        new("## Facts", EvidenceColumns),
        new("# Requirements", EvidenceColumns),
        new("## People", ["Name", "Role and organization", "What they did or said"]),
        new("## Opinions", ["Holder", "Position", PageColumn])
    ];

    /// <summary>
    /// Renders the format with empty tables so the agent can leave unsupported sections empty.
    /// </summary>
    public static string Template { get; } = string.Join(NewLine + NewLine,
        new[] { TitlePrefix + TitlePlaceholder, SummaryHeading }.Concat(Tables.Select(FormatTable)));

    /// <summary>
    /// Derives the stored title only after the document matches the schema.
    /// </summary>
    public static string ReadTitle(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var lines = markdown.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()).ToArray();
        var headings = lines.Select((line, index) => (Text: line, Index: index))
            .Where(line => line.Text.StartsWith('#')).ToArray();

        if (headings.Length != Tables.Length + 2 || !headings[0].Text.StartsWith(TitlePrefix, StringComparison.Ordinal)
            || headings[1].Text != SummaryHeading || lines.Take(headings[0].Index).Any(line => line.Length > 0))
            throw InvalidFormat();

        var title = headings[0].Text[TitlePrefix.Length..].Trim();
        if (title.Length == 0 || title == TitlePlaceholder || !Section(lines, headings, 1).Any())
            throw InvalidFormat();

        for (var i = 0; i < Tables.Length; i++)
        {
            var table = Tables[i];
            var section = i + 2;
            if (headings[section].Text != table.Heading) throw InvalidFormat();
            ValidateTable(Section(lines, headings, section).ToArray(), table.Columns);
        }

        return title;
    }

    private static string FormatTable(TableSection table) =>
        string.Join(NewLine, table.Heading, FormatRow(table.Columns), FormatRow(table.Columns.Select(_ => "---")));

    private static string FormatRow(IEnumerable<string> cells) => "| " + string.Join(" | ", cells) + " |";

    private static IEnumerable<string> Section(string[] lines, (string Text, int Index)[] headings, int section) =>
        lines[(headings[section].Index + 1)..(section + 1 < headings.Length ? headings[section + 1].Index : lines.Length)]
            .Where(line => line.Length > 0);

    private static void ValidateTable(string[] rows, string[] columns)
    {
        if (rows.Length < 2 || !Cells(rows[0]).SequenceEqual(columns)) throw InvalidFormat();
        var separator = Cells(rows[1]);
        if (separator.Length != columns.Length || !separator.All(cell => Regex.IsMatch(cell, "^:?-{3,}:?$"))
            || rows.Skip(2).Any(row => Cells(row).Length != columns.Length))
            throw InvalidFormat();
    }

    private static string[] Cells(string row)
    {
        if (!row.StartsWith('|') || !row.EndsWith('|')) throw InvalidFormat();
        return Regex.Split(row[1..^1], @"(?<!\\)\|").Select(cell => cell.Trim()).ToArray();
    }

    private static ArgumentException InvalidFormat() =>
        new("Use the work item dossier template with its required headings, executive summary and table columns.", "markdown");

    private sealed record TableSection(string Heading, string[] Columns);
}
