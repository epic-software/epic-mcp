namespace Epic.Workspace.Contracts;

/// <summary>
/// Reads hosted repositories through a provider connection of a workspace, without using a checkout.
/// </summary>
/// <remarks>
/// <para>
/// A connection is sent a host credential only when the operator approved its endpoint for its workspace.
/// Every other read is anonymous, which reads a public repository of GitHub and nothing of Azure DevOps.
/// Each failure is a <see cref="WorkspaceProviderException"/> whose
/// <see cref="WorkspaceProviderException.Failure"/> tells a caller's mistake from hidden content and from
/// a provider that could not answer. For the last, <see cref="WorkspaceProviderException.Reason"/> says why and
/// <see cref="WorkspaceProviderException.RetryAfter"/> holds the wait, when there is one.
/// </para>
/// <para>
/// Each read that takes a resolved repository refuses two of them as <see cref="WorkspaceProviderFailure.Unavailable"/>
/// before a credential is asked for and before anything is sent: one whose
/// <see cref="ResolvedHostedRepository.IsDisabled"/> is true, with the reason
/// <see cref="WorkspaceProviderUnavailableReason.RepositoryDisabled"/>, and one whose native ID is in another form than
/// a find returns it, such as a GitHub ID with a leading zero or an Azure DevOps ID in upper case. A runs read through
/// Azure DevOps, which is not supported, does not look at the ID: it refuses a disabled repository first and every other
/// one as <see cref="WorkspaceProviderFailure.InvalidRequest"/>.
/// </para>
/// </remarks>
public interface IWorkspaceHostedRepositories : IWorkspaceHostedRepositoryLookup
{
    /// <summary>
    /// Admits a provider endpoint and returns the address to register for it.
    /// </summary>
    /// <param name="provider">The provider of the connection, <c>GitHub</c> or <c>AzureDevOps</c>.</param>
    /// <param name="serviceUrl">The address the caller wrote.</param>
    /// <returns>The canonical address. It never keeps a host the caller wrote.</returns>
    /// <exception cref="WorkspaceProviderException">The provider or the address is not supported.</exception>
    Uri NormalizeServiceUrl(string provider, Uri serviceUrl);

    /// <summary>
    /// Reads the commit at the head of a fully qualified branch.
    /// </summary>
    /// <param name="connection">The provider connection to read through.</param>
    /// <param name="repository">A repository resolved through that connection.</param>
    /// <param name="refName">The branch, such as <c>refs/heads/main</c>, in at most 1,024 characters.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The full ID of the head commit, in lowercase.</returns>
    /// <exception cref="WorkspaceProviderException">
    /// <see cref="WorkspaceProviderFailure.InvalidRequest"/> when <paramref name="refName"/> is not a fully
    /// qualified branch that Git can hold, or is longer than 1,024 characters. No credential is asked for and
    /// nothing is sent then.
    /// </exception>
    Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads regular files at one pinned commit, with the commit that last changed each of them.
    /// </summary>
    /// <param name="connection">The provider connection to read through.</param>
    /// <param name="repository">A repository resolved through that connection.</param>
    /// <param name="commit">The full ID of the pinned commit.</param>
    /// <param name="files">The files to read, each once.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>One file per request, in the order of the requests.</returns>
    /// <remarks>What the files of one call share, such as the commit and a directory, is read once.</remarks>
    /// <exception cref="WorkspaceProviderException">
    /// <see cref="WorkspaceProviderFailure.InvalidRequest"/> when <paramref name="commit"/> is not a full object ID, and
    /// when an entry of <paramref name="files"/> is null or states a path or a size limit that
    /// <see cref="HostedFileRequest"/> does not admit. No credential is asked for and nothing is sent then, also not for
    /// the other files.
    /// </exception>
    Task<HostedFile[]> ReadFilesAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        HostedFileRequest[] files, CancellationToken cancellationToken);

    /// <summary>
    /// Lists every branch of a repository with the commit at its head.
    /// </summary>
    /// <param name="connection">The provider connection to read through.</param>
    /// <param name="repository">A repository resolved through that connection.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The branches, each once, in the order of the provider. A repository without a commit has none.</returns>
    /// <remarks>
    /// A name can be longer than the 1,024 characters that <see cref="ReadHeadAsync"/> admits. That read refuses such
    /// a branch as <see cref="WorkspaceProviderFailure.InvalidRequest"/>.
    /// </remarks>
    /// <exception cref="WorkspaceProviderException">
    /// The provider did not complete the list. A list that is longer than the reader follows fails as
    /// <see cref="WorkspaceProviderFailure.Unavailable"/> and is never returned in part. A list with a name
    /// that Git does not admit for a branch fails as <see cref="WorkspaceProviderFailure.InvalidMetadata"/>.
    /// </exception>
    Task<HostedBranch[]> ListBranchesAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads the entries of one folder at one pinned commit, without their content.
    /// </summary>
    /// <param name="connection">The provider connection to read through.</param>
    /// <param name="repository">A repository resolved through that connection.</param>
    /// <param name="commit">The full ID of the pinned commit.</param>
    /// <param name="request">The folder, how deep to read and the largest answer accepted.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>
    /// The entries below the folder. The folder itself is not among them. The entries are a part of the folder
    /// when <see cref="HostedTree.IsComplete"/> is false.
    /// </returns>
    /// <exception cref="WorkspaceProviderException">
    /// <see cref="WorkspaceProviderFailure.InvalidRequest"/> for a request that is not valid and for a path that
    /// names a file. A path that names nothing is <see cref="WorkspaceProviderFailure.InvalidRequest"/> on
    /// GitHub and <see cref="WorkspaceProviderFailure.NotFound"/> on Azure DevOps, which answers it like a
    /// commit or a repository the connection cannot see. A path that differs only in case from a folder of the
    /// commit is <see cref="WorkspaceProviderFailure.InvalidRequest"/> on both. <see cref="WorkspaceProviderFailure.Unavailable"/>
    /// when the answer is larger than the request accepts, and <see cref="WorkspaceProviderFailure.InvalidMetadata"/>
    /// when it holds an entry outside the folder.
    /// </exception>
    /// <remarks>
    /// The time of a hosted read bounds each request of the read, and a read can take several. The caller
    /// bounds the whole read with <paramref name="cancellationToken"/>.
    /// </remarks>
    Task<HostedTree> ReadTreeAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        HostedTreeRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Lists one page of the automated runs of a repository, newest first. Only GitHub is supported.
    /// </summary>
    /// <param name="connection">The provider connection to read through.</param>
    /// <param name="repository">A repository resolved through that connection.</param>
    /// <param name="page">The number of the page, from 1 to <see cref="HostedRunPage.MaximumPage"/>.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The runs of the page and the number of runs the provider announces.</returns>
    /// <exception cref="WorkspaceProviderException">
    /// <see cref="WorkspaceProviderFailure.InvalidRequest"/> for a page outside its range and for a connection to
    /// Azure DevOps, unless the repository is disabled, which is refused before the connection is looked at. No
    /// credential is asked for and nothing is sent then. <see cref="WorkspaceProviderFailure.NotFound"/> for a
    /// repository that does not exist or whose runs the connection cannot see.
    /// <see cref="WorkspaceProviderFailure.Unavailable"/> when the answer holds
    /// a run of another repository or is larger than 16 MiB. <see cref="WorkspaceProviderFailure.InvalidMetadata"/>
    /// when the answer states no count or no list of runs, holds more than 100 runs, or holds a run without a usable
    /// ID, attempt, head commit or repository.
    /// </exception>
    /// <remarks>
    /// One run that is not usable fails the whole page, so a page never leaves out a run without saying so.
    /// A run that starts between two reads moves the others down, so a run of one page can come back on the next.
    /// A caller that joins pages tells runs apart by <see cref="HostedRun.Id"/>.
    /// </remarks>
    Task<HostedRunPage> ListRunsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, int page,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads one automated run with every job of its latest attempt, as the provider lists them. Only GitHub is supported.
    /// </summary>
    /// <param name="connection">The provider connection to read through.</param>
    /// <param name="repository">A repository resolved through that connection.</param>
    /// <param name="runId">The provider's ID of the run, a positive number.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The run and its jobs.</returns>
    /// <exception cref="WorkspaceProviderException">
    /// <see cref="WorkspaceProviderFailure.InvalidRequest"/> for a run ID that is not positive and for a connection to
    /// Azure DevOps, unless the repository is disabled, which is refused before the connection is looked at. No
    /// credential is asked for and nothing is sent then. <see cref="WorkspaceProviderFailure.NotFound"/> for a run that
    /// does not exist or that the connection cannot see.
    /// <see cref="WorkspaceProviderFailure.Unavailable"/> when an answer is about another
    /// repository or run or a later attempt, and when the provider did not complete the list of jobs, which is never
    /// returned in part. <see cref="WorkspaceProviderFailure.InvalidMetadata"/> when the run or a job lacks a fact that
    /// identifies it, and when a page holds more than 100 jobs.
    /// </exception>
    /// <remarks>
    /// The read takes one request for the run and one for each 100 jobs: two for most runs, and at most 101. The
    /// time of a hosted read bounds each request. The caller bounds the whole read with
    /// <paramref name="cancellationToken"/>.
    /// </remarks>
    Task<HostedRunDetail> ReadRunAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, long runId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Routes an admitted hosted repository URL to the provider that must verify its identity.
/// </summary>
/// <param name="Provider">The Workspace provider name of the URL.</param>
/// <param name="ServiceUrl">The canonical endpoint to register in the workspace.</param>
/// <param name="Locator">The repository locator to resolve through that endpoint.</param>
public sealed record HostedRepositoryAddress(string Provider, Uri ServiceUrl, string Locator);

/// <summary>
/// Holds verified provider data that can be compared across display-name and locator changes.
/// </summary>
/// <param name="Identity">The provider's stable identity of the repository.</param>
/// <param name="Locator">The provider's current address of the repository.</param>
/// <param name="Name">The current name of the repository.</param>
/// <param name="CloneUrl">The address Git clones from.</param>
public sealed record ResolvedHostedRepository(ProviderRepositoryDto Identity, string Locator, string Name, Uri CloneUrl)
{
    /// <summary>
    /// The fully qualified branch the provider opens by default, such as <c>refs/heads/main</c>, or null when
    /// the provider names none that can be used. It is the setting of the provider and need not name a branch
    /// that exists: a repository without a commit can have the setting and no branch.
    /// </summary>
    public string? DefaultBranch { get; init; }

    /// <summary>
    /// The provider's stable ID of who owns the repository, or null when the provider states none or one that is
    /// not valid. On GitHub it is the ID of the owning account as decimal text. On Azure DevOps it is the ID of
    /// the project, in lowercase with hyphens, because Azure DevOps states no other owner. An invalid ID does not
    /// fail the read, so a caller that compares owners treats null as an owner that is not known.
    /// </summary>
    public string? OwnerId { get; init; }

    /// <summary>
    /// Whether anyone can read the repository without a credential, or null when the provider states nothing
    /// usable. A caller treats null as not known to be public. On Azure DevOps it is the visibility of the project,
    /// because Azure DevOps states none for a repository.
    /// </summary>
    public HostedRepositoryVisibility? Visibility { get; init; }

    /// <summary>
    /// True when the provider states that the repository is disabled, so its code cannot be used. False when the
    /// provider states nothing. A flag that is not a boolean fails the read as
    /// <see cref="WorkspaceProviderFailure.InvalidMetadata"/>. Only a listing returns a repository with true. A
    /// find of a disabled repository fails with <see cref="WorkspaceProviderUnavailableReason.RepositoryDisabled"/>,
    /// and so does each read of its branches, its code or its runs.
    /// </summary>
    public bool IsDisabled { get; init; }
}

/// <summary>
/// Selects one file of a hosted repository and bounds its size.
/// </summary>
/// <param name="Path">
/// The forward-slash path of the file in the repository, without a leading or trailing slash. An empty path, a path with
/// an empty, <c>.</c> or <c>..</c> segment, a backslash or a control character, and a path longer than
/// <see cref="HostedTreeRequest.MaximumPathLength"/>, is refused as <see cref="WorkspaceProviderFailure.InvalidRequest"/>.
/// </param>
/// <param name="SizeLimit">
/// The largest file accepted, in bytes, from 1 to <see cref="HostedTreeRequest.MaximumSizeLimit"/>. Another value is
/// refused as <see cref="WorkspaceProviderFailure.InvalidRequest"/>.
/// </param>
public sealed record HostedFileRequest(string Path, int SizeLimit);

/// <summary>
/// Supplies the exact bytes of a file at a commit and the commit that last changed it.
/// </summary>
/// <param name="Path">The path that was requested.</param>
/// <param name="Content">The bytes of the Git blob.</param>
/// <param name="LastChangedCommit">The full ID of the last commit, at or before the pinned one, that changed the file.</param>
public sealed record HostedFile(string Path, byte[] Content, string LastChangedCommit);
