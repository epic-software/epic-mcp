namespace Epic.Mcp;

/// <summary>Lets Workspace show durable review data without depending on the Findings module assembly.</summary>
public interface IWorkspaceReviewCatalog
{
    /// <summary>Returns registered workspaces and their linked review records.</summary>
    ValueTask<WorkspaceReviewRepository[]> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Reads Finding summaries across repositories, including those without pull requests.</summary>
    ValueTask<WorkspaceFinding[]> ReadFindingsAsync(CancellationToken cancellationToken);

    /// <summary>Reads retained Flags and their review state.</summary>
    ValueTask<WorkspaceFlag[]> ReadFlagsAsync(CancellationToken cancellationToken);
}

/// <summary>Applies an explicit local review decision.</summary>
public interface IWorkspaceFlagReview
{
    /// <summary>Accepts or dismisses a raised Flag and persists the result.</summary>
    ValueTask<string?> DecideAsync(string id, bool accept, string actor, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>Projects the retained Flag, pull request scope and optional accepted Finding.</summary>
public sealed record WorkspaceFlag(string Id, string DisplayId, string RepositoryKey, long? PullRequestNumber, string? PullRequestUrl,
    string? Branch, string Status, DateTimeOffset RaisedAt, string? FindingId, WorkspaceFindingRevision Revision);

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

/// <summary>Connects a workspace checkout to its repository-scoped review records.</summary>
public sealed record WorkspaceReviewRepository(string WorkspaceName, string RepositoryName, string? ShortName, string? CheckoutPath,
    string RepositoryId, WorkspaceReviewPullRequest[] PullRequests);

/// <summary>Shows provider context and the Findings attached to one pull request.</summary>
public sealed record WorkspaceReviewPullRequest(long? Number, string? ExternalReference, string? Title,
    string? Status, bool? IsDraft, string? WebUrl, DateTimeOffset ObservedAtUtc, WorkspaceReviewFinding[] Findings);

/// <summary>Summarizes durable authored evidence for a pull request.</summary>
public sealed record WorkspaceReviewFinding(string Id, string DisplayId, string Title, string Description, string Severity);
