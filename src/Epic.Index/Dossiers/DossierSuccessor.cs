namespace Epic.Index;

/// <summary>
/// Names the revision that attaches one more document to a dossier and changes nothing else.
/// </summary>
/// <param name="RevisionId">The identity of the new revision.</param>
/// <param name="ExecutiveSummary">The executive summary of the new revision.</param>
/// <param name="RequestHash">The hash of the request that creates the revision.</param>
/// <param name="CreatedAt">The time of the save.</param>
/// <param name="DocumentId">The document the revision attaches, beside those of its predecessor.</param>
public sealed record DossierSuccessor(Guid RevisionId, string ExecutiveSummary, string RequestHash, DateTimeOffset CreatedAt,
    string DocumentId);
