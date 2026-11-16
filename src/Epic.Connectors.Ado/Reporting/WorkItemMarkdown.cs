using System.Globalization;
using System.Text;
using Epic.Connectors.Ado.Work;

namespace Epic.Connectors.Ado.Reporting;

/// <summary>
/// Renders a work item with its direct links as Markdown. Nothing here reaches Azure DevOps or the file system.
/// </summary>
/// <remarks>
/// A work item is a heading, a table of its single-line fields, a section for every field that spans lines,
/// then its steps, attachments and discussion. The children and the other linked work items follow, each
/// rendered the same way two levels deeper.
/// </remarks>
internal static class WorkItemMarkdown
{
    private const int MaxHeadingLevel = 6;
    private const string LineBreak = "\r\n";
    private const string StepIndent = "   ";

    /// <summary>
    /// The fields that the heading and the first rows of the table show already.
    /// </summary>
    private static readonly HashSet<string> s_headingFields =
    [
        WorkItemFields.Id, WorkItemFields.Type, WorkItemFields.Title, WorkItemFields.State, WorkItemFields.AssignedTo
    ];

    /// <summary>
    /// Renders the report.
    /// </summary>
    /// <param name="context">The work item with the work items it links to.</param>
    /// <returns>Markdown with CRLF line endings only.</returns>
    internal static string Render(WorkItemReportContext context)
    {
        var text = new StringBuilder();
        AppendWorkItem(text, context.Root, level: 1);
        AppendLinked(text, level: 2, "Children", context.Children);
        AppendLinked(text, level: 2, "Related", context.Related);
        return text.ToString().ReplaceLineEndings(LineBreak);
    }

    private static void AppendWorkItem(StringBuilder text, WorkItemEvidence item, int level)
    {
        AppendHeading(text, level, string.Create(CultureInfo.InvariantCulture, $"{item.Type} {item.Id}: {item.Title}"));
        AppendFields(text, level, item);
        AppendSteps(text, level + 1, item.Steps);
        AppendAttachments(text, level + 1, item.Attachments);
        AppendComments(text, level + 1, item.Comments);
    }

    private static void AppendLinked(StringBuilder text, int level, string title, IReadOnlyList<WorkItemEvidence> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        AppendHeading(text, level, title);
        foreach (WorkItemEvidence item in items)
        {
            AppendWorkItem(text, item, level + 1);
        }
    }

    private static void AppendFields(StringBuilder text, int level, WorkItemEvidence item)
    {
        var rows = new List<(string Label, string Value)> { ("State", item.State) };
        if (item.AssignedTo is not null)
        {
            rows.Add(("Assigned to", item.AssignedTo));
        }

        var sections = new List<(string Label, string Value)>();
        foreach (KeyValuePair<string, string> field in item.Fields
            .Where(field => !s_headingFields.Contains(field.Key))
            .OrderBy(field => field.Key, StringComparer.Ordinal))
        {
            string value = HtmlText.ToPlainText(field.Value);
            if (value.Length > 0)
            {
                (value.Contains('\n', StringComparison.Ordinal) ? sections : rows).Add((ToLabel(field.Key), value));
            }
        }

        text.AppendLine("| | |").AppendLine("| - | - |");
        foreach ((string label, string value) in rows)
        {
            text.Append("| ").Append(MarkdownText.Cell(label)).Append(" | ").Append(MarkdownText.Cell(value)).AppendLine(" |");
        }

        text.AppendLine();
        foreach ((string label, string value) in sections)
        {
            AppendHeading(text, level + 1, label);
            text.AppendLine(MarkdownText.Block(value)).AppendLine();
        }
    }

    private static void AppendSteps(StringBuilder text, int level, IReadOnlyList<TestStep> steps)
    {
        if (steps.Count == 0)
        {
            return;
        }

        AppendHeading(text, level, "Steps");
        for (int index = 0; index < steps.Count; index++)
        {
            TestStep step = steps[index];
            text.Append(CultureInfo.InvariantCulture, $"{index + 1}. ").AppendLine(ToStepText(step.Action));
            string expected = ToStepText(step.ExpectedResult);
            if (expected.Length > 0)
            {
                text.Append(StepIndent).Append("Expected: ").AppendLine(expected);
            }

            if (step.SharedStepsId is { } sharedStepsId)
            {
                text.Append(StepIndent).Append(CultureInfo.InvariantCulture, $"Shared steps: {sharedStepsId}").AppendLine();
            }
        }

        text.AppendLine();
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
            text.Append("- [").Append(MarkdownText.LinkLabel(attachment.Name)).Append("](")
                .Append(MarkdownText.LinkTarget(attachment.Url)).AppendLine(")");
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
            text.Append("**").Append(MarkdownText.Inline(comment.Author)).Append("**, ")
                .AppendLine(comment.CreatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).AppendLine();
            text.AppendLine(MarkdownText.Block(HtmlText.ToPlainText(comment.Text))).AppendLine();
        }
    }

    private static void AppendHeading(StringBuilder text, int level, string title) =>
        text.Append('#', Math.Min(level, MaxHeadingLevel)).Append(' ').AppendLine(MarkdownText.Inline(title)).AppendLine();

    /// <summary>
    /// Shows a field by the last part of its reference name, such as Description for System.Description.
    /// </summary>
    private static string ToLabel(string referenceName) =>
        referenceName[(referenceName.LastIndexOf('.', StringComparison.Ordinal) + 1)..];

    /// <summary>
    /// Writes the text of a step so that its later lines stay inside the numbered item.
    /// </summary>
    private static string ToStepText(string value) =>
        MarkdownText.Block(HtmlText.ToPlainText(value)).Replace("\n", "\n" + StepIndent, StringComparison.Ordinal);
}
