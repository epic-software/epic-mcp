using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Epic.Connectors.Ado.TestCases;
using Epic.Connectors.Ado.Work;

namespace Epic.Connectors.Ado.Reporting;

/// <summary>
/// Renders an item as a heading, a table of single-line fields, a section per multi-line field, then its attachments, comments, linked items or steps.
/// </summary>
public sealed partial class MarkdownWriter : IMarkdownWriter
{
    private const int MaxHeadingLevel = 6;
    private static readonly HashSet<string> HeadingFields = ["System.Id", "System.WorkItemType", "System.Title", "System.State", "System.AssignedTo"];

    /// <inheritdoc />
    public string Render(RelatedWorkItems workItems)
    {
        ArgumentNullException.ThrowIfNull(workItems);
        var text = new StringBuilder();
        AppendWorkItem(text, workItems.Root, 1, workItems.TestCases.ToDictionary(item => item.Id));
        return text.ToString().ReplaceLineEndings("\r\n");
    }

    /// <inheritdoc />
    public Task<string> WriteAsync(RelatedWorkItems workItems, string directory, CancellationToken cancellationToken) =>
        WriteAsync(Render(workItems), directory, $"work-item-{workItems.Root.Id}", cancellationToken);

    /// <inheritdoc />
    public Task<string> WriteAsync(WorkItemInfo workItem, string directory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        var text = new StringBuilder();
        AppendWorkItem(text, workItem, 1);
        return WriteAsync(text.ToString(), directory, $"work-item-{workItem.Id}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<string> WriteAsync(TestCaseInfo testCase, string directory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        var text = new StringBuilder();
        AppendHeader(text, 1, testCase);
        AppendSteps(text, 2, testCase.Steps);
        return WriteAsync(text.ToString(), directory, $"test-case-{testCase.Id}", cancellationToken);
    }

    private static async Task<string> WriteAsync(string text, string directory, string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name + ".md");
        await File.WriteAllTextAsync(path, text.ReplaceLineEndings("\r\n"), cancellationToken);
        return path;
    }

    private static void AppendWorkItem(StringBuilder text, WorkItemInfo item, int level, IReadOnlyDictionary<int, TestCaseInfo>? testCases = null)
    {
        TestCaseInfo? testCase = testCases?.GetValueOrDefault(item.Id);
        AppendHeader(text, level, item, testCase?.Fields ?? item.Fields);
        if (testCase is not null)
        {
            AppendSteps(text, level + 1, testCase.Steps);
        }

        AppendAttachments(text, level + 1, item.Attachments);
        AppendComments(text, level + 1, item.Comments);
        AppendLinked(text, level + 1, "Children", item.Children, testCases);
        AppendLinked(text, level + 1, "Related", item.Related, testCases);
    }

    private static void AppendHeader(StringBuilder text, int level, WorkItemInfo item, IReadOnlyDictionary<string, string> fields)
    {
        AppendHeading(text, level, $"{item.Type} {item.Id}: {item.Title}");
        AppendFields(text, level, item.State, item.AssignedTo, fields);
    }

    private static void AppendHeader(StringBuilder text, int level, TestCaseInfo item)
    {
        AppendHeading(text, level, $"Test Case {item.Id}: {item.Title}");
        AppendFields(text, level, item.State, item.AssignedTo, item.Fields);
    }

    private static void AppendFields(StringBuilder text, int level, string state, string? assignedTo, IReadOnlyDictionary<string, string> fields)
    {
        var rows = new List<(string Label, string Value)> { ("State", state) };
        if (assignedTo is not null)
        {
            rows.Add(("Assigned to", assignedTo));
        }

        var sections = new List<(string Label, string Value)>();
        foreach (KeyValuePair<string, string> field in fields.Where(field => !HeadingFields.Contains(field.Key)).OrderBy(field => field.Key, StringComparer.Ordinal))
        {
            var value = PlainText(field.Value);
            if (value.Length > 0)
            {
                (value.Contains('\n') ? sections : rows).Add((Label(field.Key), value));
            }
        }
        text.AppendLine("| | |").AppendLine("| - | - |");
        foreach ((string? label, string? value) in rows)
        {
            text.Append("| ").Append(label).Append(" | ").Append(value.Replace("|", "\\|")).AppendLine(" |");
        }

        text.AppendLine();
        foreach ((string? label, string? value) in sections)
        {
            AppendHeading(text, level + 1, label);
            text.AppendLine(value).AppendLine();
        }
    }

    private static void AppendAttachments(StringBuilder text, int level, IReadOnlyList<WorkItemAttachment> attachments)
    {
        if (attachments.Count == 0)
        {
            return;
        }

        AppendHeading(text, level, "Attachments");
        foreach (WorkItemAttachment attachment in attachments)
        {
            text.Append("- [").Append(attachment.Name).Append("](").Append(attachment.Url.AbsoluteUri).AppendLine(")");
        }

        text.AppendLine();
    }

    private static void AppendComments(StringBuilder text, int level, IReadOnlyList<WorkItemComment> comments)
    {
        if (comments.Count == 0)
        {
            return;
        }

        AppendHeading(text, level, "Comments");
        foreach (WorkItemComment comment in comments)
        {
            text.Append("**").Append(comment.Author).Append("**, ").AppendLine(comment.CreatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).AppendLine();
            text.AppendLine(PlainText(comment.Text)).AppendLine();
        }
    }

    private static void AppendLinked(StringBuilder text, int level, string title, IReadOnlyList<WorkItemInfo> items,
        IReadOnlyDictionary<int, TestCaseInfo>? testCases)
    {
        if (items.Count == 0)
        {
            return;
        }

        AppendHeading(text, level, title);
        foreach (WorkItemInfo item in items)
        {
            AppendWorkItem(text, item, level + 1, testCases);
        }
    }

    private static void AppendSteps(StringBuilder text, int level, IReadOnlyList<TestStep> steps)
    {
        if (steps.Count == 0)
        {
            return;
        }

        AppendHeading(text, level, "Steps");
        for (var index = 0; index < steps.Count; index++)
        {
            TestStep step = steps[index];
            text.Append(index + 1).Append(". ").AppendLine(Indent(PlainText(step.Action)));
            var expected = PlainText(step.ExpectedResult);
            if (expected.Length > 0)
            {
                text.Append("   Expected: ").AppendLine(Indent(expected));
            }

            if (step.SharedStepsId is { } sharedStepsId)
            {
                text.Append("   Shared steps: ").Append(sharedStepsId).AppendLine();
            }
        }
        text.AppendLine();
    }

    private static void AppendHeading(StringBuilder text, int level, string title) =>
        text.Append('#', Math.Min(level, MaxHeadingLevel)).Append(' ').AppendLine(title).AppendLine();

    private static string Label(string referenceName) => referenceName[(referenceName.LastIndexOf('.') + 1)..];

    private static string Indent(string text) => text.Replace("\n", "\n   ");

    private static string PlainText(string value)
    {
        var text = value.Replace("\r", string.Empty);
        if (Markup().IsMatch(text))
        {
            text = BlockEnd().Replace(text, "\n");
            text = ListItem().Replace(text, "- ");
            text = Tag().Replace(text, string.Empty);
        }
        text = WebUtility.HtmlDecode(text).Replace('\u00A0', ' ');
        text = TrailingSpace().Replace(text, string.Empty);
        return BlankLines().Replace(text, "\n\n").Trim();
    }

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
