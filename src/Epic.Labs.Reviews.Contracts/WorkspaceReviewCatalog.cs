namespace Epic.Labs.Reviews.Contracts;

/// <summary>Lets app hosts read durable review data without loading Reviews application code.</summary>
public interface IWorkspaceReviewCatalog
{
    /// <summary>Reads Findings and Flags from the same committed review state.</summary>
    ValueTask<WorkspaceReviewSnapshot> ReadAsync(Guid workspaceId, CancellationToken cancellationToken);
}

/// <summary>Keeps Flag decisions and their resulting Findings together in the catalog.</summary>
public sealed record WorkspaceReviewSnapshot(WorkspaceFinding[] Findings, WorkspaceFlag[] Flags);

/// <summary>Applies an explicit local review decision.</summary>
public interface IWorkspaceFlagReview
{
    /// <summary>Accepts or dismisses a raised Flag and persists the result.</summary>
    ValueTask<string?> DecideAsync(Guid workspaceId, string id, bool accept, string actor, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>Projects the retained Flag, pull request scope and optional accepted Finding.</summary>
public sealed record WorkspaceFlag(string Id, string DisplayId, string RepositoryKey, long? PullRequestNumber, string? PullRequestUrl,
    string? Branch, string Status, DateTimeOffset RaisedAt, string? FindingId, WorkspaceFindingRevision Revision, string? RepositoryName);

/// <summary>Projects the retained identity, revision summaries and review scope.</summary>
public sealed record WorkspaceFinding(string Id, string DisplayId, string RepositoryKey, string? RepositoryName,
    long? PullRequestNumber, string? PullRequestUrl, string? Branch, string? SourceFlagId,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, WorkspaceFindingRevision InitialRevision, WorkspaceFindingRevision CurrentRevision,
    WorkspaceFlagAttribution? RaisedBy = null);

/// <summary>Identifies who raised the source Flag and when.</summary>
public sealed record WorkspaceFlagAttribution(string Name, DateTimeOffset RaisedAt, string FlagDisplayId);

/// <summary>Provides scoped review evidence without sending the full report to the client.</summary>
public sealed record WorkspaceFindingRevision(string Id, string Title, string Description, string Severity,
    WorkspaceChainStep[]? ChainOfEvents = null, WorkspaceCodeExcerpt[]? CodeExcerpts = null, string? ClaimAssessment = null,
    string? ReproductionPlan = null, string? ReporterName = null, string? PrimaryCodeExcerptId = null,
    int? ReproductionRunCount = null, string? ClaimRationale = null, string? Likelihood = null);

/// <summary>Connects an explanation to supporting evidence when supplied.</summary>
public sealed record WorkspaceChainStep(string Description, string? CodeExcerptId);

/// <summary>Provides the authored snippet and source placement for display.</summary>
public sealed record WorkspaceCodeExcerpt(string? Id, string Path, string? Lines, string Text, string Commit,
    WorkspaceLineRange[] HighlightedRanges);

/// <summary>Preserves an inclusive line range from retained evidence.</summary>
public sealed record WorkspaceLineRange(int StartLine, int EndLine);
