using Epic.Mcp;
using Epic.Reviews.Contracts.Issues;

namespace Epic.Modules.Reviews.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in the <c>Epic.Reviews.Contracts/Issues</c> folder.
/// </summary>
internal static class IssuesSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (IssueReferenceDto value) => value.Repository, "The repository the issue was opened in." },
        { (IssueReferenceDto value) => value.Number, "Number of the issue in its repository." },
        { (IssueReferenceDto value) => value.IssueId, "The provider's own ID of the issue." },
        { (IssueReferenceDto value) => value.WebUrl, "Address of the issue page at its provider." }
    };
}
