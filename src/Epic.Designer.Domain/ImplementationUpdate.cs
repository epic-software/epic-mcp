namespace Epic.Designer.Domain;

/// <summary>
/// Identifies the hosted repository by the provider's stable key and routing locator.
/// </summary>
public sealed record GitRepositorySource(Guid Id, Guid WorkspaceId, Guid ProviderConnectionId, string Provider,
    string ProviderOrganization, string NativeRepositoryId, string RepositoryLocator, string RepositoryName);

/// <summary>
/// Pins the reference and commit that were actually inspected.
/// </summary>
public sealed record GitSourceBaseline(Guid GitRepositorySourceId, string RefName, string ScannedHeadCommit, DateTimeOffset ScannedAtUtc);

/// <summary>
/// Retains the exact selection and file provenance independently of later branch movement.
/// </summary>
public sealed record CodeLocation(Guid GitRepositorySourceId, string RelativePath, int StartLine, int EndLine,
    string Excerpt, string LastChangedCommit, string Explanation, string? ArchiveEntryPath = null);
