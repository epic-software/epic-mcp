namespace Epic.Designer.Contracts;

/// <summary>
/// Gives a storage without provider access a hosted repository as a PC resolved it at the provider.
/// </summary>
/// <param name="Provider">GitHub or AzureDevOps.</param>
/// <param name="ServiceUrl">Base URL of the provider, from which a reader builds the address of the repository.</param>
/// <param name="ProviderOrganization">Address of the owner or organization at the provider, such as https://github.com/owner.</param>
/// <param name="NativeRepositoryId">The provider's stable ID of the repository.</param>
/// <param name="RepositoryLocator">The repository as the provider names it.</param>
/// <param name="RepositoryName">Display name of the repository.</param>
public sealed record ResolvedGitSource(
    string Provider,
    Uri ServiceUrl,
    string ProviderOrganization,
    string NativeRepositoryId,
    string RepositoryLocator,
    string RepositoryName);

/// <summary>
/// Returns a registered source as it is stored, with the latest recorded scan of one branch.
/// </summary>
/// <param name="Source">The source with the provider labels of its last registration.</param>
/// <param name="LatestRecordedScan">The head of the latest recorded assessment on the branch; null when none was recorded or no branch was asked for.</param>
public sealed record RecordedGitSource(GitSourceDetail Source, GitBaselineDetail? LatestRecordedScan);

/// <summary>
/// Returns one page of the registered sources of a workspace.
/// </summary>
/// <param name="Sources">At most 200 sources, by provider and repository name.</param>
/// <param name="NextSkip">Pass as skip to read the next page; null when there is none.</param>
public sealed record RecordedGitSources(GitSourceDetail[] Sources, int? NextSkip);

/// <summary>
/// Names the reference that a link made or kept.
/// </summary>
/// <param name="ReferenceId">ID of the reference, which unlinks the item.</param>
/// <param name="Note">What the link changed elsewhere, in one sentence; null when it changed nothing there.</param>
public sealed record LinkedWorkItem(Guid ReferenceId, string? Note);

/// <summary>
/// Completes one selected range with what a PC read of it at the provider.
/// </summary>
/// <param name="LastChangedCommit">Full ID of the last commit that changed the file at the inspected commit.</param>
/// <param name="Excerpt">The exact text of the lines, which can be empty; null when the text was left out.</param>
public sealed record CapturedCode(string LastChangedCommit, string? Excerpt);

/// <summary>
/// Gives a storage without provider access an assessment that a PC checked at the provider, complete.
/// </summary>
/// <param name="DomainId">ID of the domain that owns the scenario.</param>
/// <param name="ScenarioId">ID of the scenario whose flows hold the step.</param>
/// <param name="Update">The assessment. It carries no preview ID, because a preview exists on the PC that made it only.</param>
/// <param name="ScannedAtUtc">When the PC read the branch head, in UTC.</param>
/// <param name="Code">What was read of each location of <paramref name="Update"/>, in the same order.</param>
public sealed record CompleteImplementationUpdate(
    string DomainId,
    string ScenarioId,
    RecordImplementationUpdate Update,
    DateTimeOffset ScannedAtUtc,
    CapturedCode[] Code);

/// <summary>
/// Gives a storage without provider access a work item as a PC resolved it at the provider.
/// </summary>
/// <param name="Provider">The provider, such as AzureDevOps.</param>
/// <param name="ServiceUrl">Base URL of the provider. The address of the item lies below it.</param>
/// <param name="Item">The work item as the provider reported it at the link.</param>
public sealed record ResolvedWorkItem(string Provider, Uri ServiceUrl, WorkItemSummary Item);
