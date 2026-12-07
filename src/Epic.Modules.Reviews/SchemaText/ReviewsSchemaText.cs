using Epic.Mcp;

namespace Epic.Modules.Reviews.SchemaText;

/// <summary>
/// Collects what a model reads for the members of the records the Reviews tools take and return.
/// </summary>
/// <remarks>
/// The records live in contract and application projects, which carry no text for a model. Each table names
/// the records of one source file.
/// </remarks>
internal static class ReviewsSchemaText
{
    /// <summary>
    /// Gets the text of every table, for registering the module's tools.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        CommentsSchemaText.Descriptions,
        EvidenceSchemaText.Descriptions,
        FindingsSchemaText.Descriptions,
        IssuesSchemaText.Descriptions,
        ProviderRepositoryDtoSchemaText.Descriptions,
        PullRequestsSchemaText.Descriptions,
        RegisterFlagSchemaText.Descriptions,
        ReviewContractsSchemaText.Descriptions,
        ReviewEvidenceSchemaText.Descriptions,
        ReviewQueriesSchemaText.Descriptions
    };
}
