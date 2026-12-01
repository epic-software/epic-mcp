using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Selects a supported provider endpoint in the workspace's organization.
/// </summary>
public sealed record RegisterDesignerProvider(Guid WorkspaceId, string Provider, Uri ServiceUrl);

/// <summary>
/// Exposes an endpoint without exposing its authentication material.
/// </summary>
public sealed record DesignerProvider(Guid Id, string Provider, Uri ServiceUrl);

/// <summary>
/// Registers a hosted repository independently of any working checkout.
/// </summary>
public sealed record RegisterGitSource(Guid WorkspaceId, Guid ProviderConnectionId, string RepositoryLocator);

/// <summary>
/// Identifies the hosted source and the provider's stable repository key.
/// </summary>
public sealed record GitSourceDetail(Guid Id, Guid WorkspaceId, Guid ProviderConnectionId, string Provider,
    string ProviderOrganization, string NativeRepositoryId, string RepositoryLocator, string RepositoryName);

/// <summary>
/// Reports the captured head and when it was observed.
/// </summary>
public sealed record GitBaselineDetail(string RefName, string ScannedHeadCommit, DateTimeOffset ScannedAtUtc);

/// <summary>
/// Keeps the latest recorded inspection distinct from the provider's current head.
/// </summary>
public sealed record GitSourceInspection(GitSourceDetail Source, GitBaselineDetail? LatestRecordedScan, GitBaselineDetail CurrentHead);

/// <summary>
/// Identifies the code selected by the reviewer. The server supplies the excerpt and path history.
/// </summary>
public sealed record CodeLocationInput(string RelativePath, int StartLine, int EndLine, string Explanation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ArchiveEntryPath = null);

/// <summary>
/// Retains exact text and the last change of the tracked file, including when the excerpt comes from an archive entry.
/// </summary>
public sealed record CodeLocationDetail(Guid GitRepositorySourceId, string RelativePath, int StartLine, int EndLine,
    string Excerpt, string LastChangedCommit, string Explanation, string? ArchiveEntryPath = null);

/// <summary>
/// Selects a path and line range before the reviewer has seen the code.
/// </summary>
public sealed record CodeRange(string RelativePath, int StartLine, int EndLine, string? ArchiveEntryPath = null);

/// <summary>
/// Reports the currently accessible sources and whether a provider could not be checked.
/// </summary>
public sealed record GitSourceCatalog(GitSourceDetail[] Sources, bool EvidenceUnavailable);

/// <summary>
/// Previews selected locations at the head the reviewer expects to inspect.
/// </summary>
public sealed record InspectGitCode(Guid WorkspaceId, Guid GitRepositorySourceId, string RefName,
    string ScannedHeadCommit, CodeRange[] Ranges);

/// <summary>
/// Returns verified locations together with the baseline that was inspected.
/// </summary>
public sealed record GitInspectionEvidence(Guid PreviewId, GitSourceDetail Source, GitBaselineDetail Baseline, CodeLocationDetail[] Locations);
