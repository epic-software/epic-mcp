using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Resolves provider-owned repository identities and reads immutable Git data without using agent checkouts.
/// </summary>
public interface IHostedGitSourceReader
{
    /// <summary>
    /// Confirms provider compatibility and yields an endpoint suitable for registration.
    /// </summary>
    Uri NormalizeServiceUrl(string provider, Uri serviceUrl);

    /// <summary>
    /// Resolves a locator to the repository's stable identity and verified clone address.
    /// </summary>
    Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken);

    /// <summary>
    /// Checks that the registered identity remains readable and returns its current labels and routing.
    /// </summary>
    Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, GitRepositorySource source,
        CancellationToken cancellationToken);

    /// <summary>
    /// Resolves the selected, fully qualified hosted branch ref.
    /// </summary>
    Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads full path history and exact file ranges at the supplied immutable commit.
    /// </summary>
    Task<CodeLocation[]> ReadLocationsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, GitSourceBaseline baseline,
        CodeLocationInput[] locations, CancellationToken cancellationToken);
}
