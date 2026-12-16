using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests.DesignerReading;

/// <summary>
/// Stands in for the hosted Git reader, which no read by address reaches: every member refuses.
/// </summary>
internal sealed class UnreachedGitSource : IHostedGitSourceReader
{
    private const string Unreached = "A read by address never reaches a Git host.";

    /// <inheritdoc />
    public Uri NormalizeServiceUrl(string provider, Uri serviceUrl) => throw new NotSupportedException(Unreached);

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken) =>
        throw new NotSupportedException(Unreached);

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, GitRepositorySource source,
        CancellationToken cancellationToken) => throw new NotSupportedException(Unreached);

    /// <inheritdoc />
    public Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName,
        CancellationToken cancellationToken) => throw new NotSupportedException(Unreached);

    /// <inheritdoc />
    public Task<CodeLocation[]> ReadLocationsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, GitSourceBaseline baseline,
        CodeLocationInput[] locations, CancellationToken cancellationToken) => throw new NotSupportedException(Unreached);
}
