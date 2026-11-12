using Epic.Connectors.Ado.TestCases;
using Epic.Connectors.Ado.Work;

namespace Epic.Connectors.Ado.Reporting;

/// <summary>
/// Writes work items and test cases as markdown files.
/// </summary>
public interface IMarkdownWriter
{
    /// <summary>
    /// Renders report context for callers that send Markdown directly instead of writing a file.
    /// </summary>
    /// <param name="workItems">Retrieved context, including parsed test cases.</param>
    /// <returns>UTF-16 Markdown text with CRLF line endings.</returns>
    string Render(RelatedWorkItems workItems);

    /// <summary>
    /// Writes the complete work item context with expanded test steps to work-item-{id}.md.
    /// </summary>
    /// <param name="workItems">Retrieved context, including parsed test cases.</param>
    /// <param name="directory">Target directory, created when missing.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>Path of the written file.</returns>
    Task<string> WriteAsync(RelatedWorkItems workItems, string directory, CancellationToken cancellationToken);

    /// <summary>
    /// Writes one work item with its linked items, attachments and comments to work-item-{id}.md in the directory.
    /// </summary>
    /// <param name="workItem">Work item to write.</param>
    /// <param name="directory">Target directory, created when missing.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>Path of the written file.</returns>
    Task<string> WriteAsync(WorkItemInfo workItem, string directory, CancellationToken cancellationToken);

    /// <summary>
    /// Writes one test case with its steps to test-case-{id}.md in the directory.
    /// </summary>
    /// <param name="testCase">Test case to write.</param>
    /// <param name="directory">Target directory, created when missing.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>Path of the written file.</returns>
    Task<string> WriteAsync(TestCaseInfo testCase, string directory, CancellationToken cancellationToken);
}
