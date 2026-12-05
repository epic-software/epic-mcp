using System.Collections.Concurrent;
using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Checks current provider access to registered sources for every workflow that shows or records evidence.
/// </summary>
/// <remarks>
/// The provider is asked on every call and nothing is cached, because current read access is what
/// authorizes a caller to see retained evidence. Instances hold no state and are safe from any thread.
/// </remarks>
/// <param name="providers">The provider connections of the workspace's organization.</param>
/// <param name="git">The hosted Git reader that verifies a repository identity.</param>
/// <param name="diagnostics">Receives diagnostic events, or null to report nothing.</param>
public sealed class HostedSourceAccess(IWorkspaceProviderConnectionReader providers, IHostedGitSourceReader git,
    IDesignerDiagnostics? diagnostics = null)
{
    /// <summary>
    /// Finds a provider connection in the workspace, or reports it as unavailable.
    /// </summary>
    /// <exception cref="DesignerNotFoundException">The workspace has no such connection.</exception>
    internal WorkspaceProviderConnection Connection(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken) =>
        providers.Find(workspaceId, connectionId, cancellationToken)
        ?? throw new DesignerNotFoundException("The provider connection is unavailable.");

    /// <summary>
    /// Requires current access to the retained provider identity.
    /// </summary>
    /// <exception cref="DesignerNotFoundException">The connection or the repository is not visible.</exception>
    /// <exception cref="DesignerSourceException">The provider failed or returned another repository.</exception>
    internal async Task<(WorkspaceProviderConnection Connection, ResolvedHostedRepository Repository)> ResolveAsync(
        GitRepositorySource source, CancellationToken cancellationToken)
    {
        WorkspaceProviderConnection connection = Connection(source.WorkspaceId, source.ProviderConnectionId, cancellationToken);
        ResolvedHostedRepository resolved = await git.ResolveAsync(connection, source, cancellationToken).ConfigureAwait(false);
        if (source.Provider != resolved.Identity.Provider || source.NativeRepositoryId != resolved.Identity.NativeRepositoryId)
        {
            throw new DesignerSourceException("The provider returned a different repository identity.");
        }

        return (connection, resolved);
    }

    /// <summary>
    /// Checks sources concurrently with a shared deadline and retains a safe availability signal.
    /// </summary>
    /// <returns>
    /// The sources that can be read now, with their current provider labels, and whether a source could
    /// not be checked. A source that is not visible is left out without raising that signal.
    /// </returns>
    internal async Task<VisibleSources> VisibleAsync(IEnumerable<GitRepositorySource> sources, CancellationToken cancellationToken)
    {
        GitRepositorySource[] candidates = sources.DistinctBy(source => source.Id).ToArray();
        var access = new ConcurrentDictionary<Guid, SourceAccess>();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            await Parallel.ForEachAsync(candidates, new ParallelOptions { CancellationToken = deadline.Token, MaxDegreeOfParallelism = 4 },
                async (source, token) =>
                {
                    try
                    {
                        ResolvedHostedRepository repository = (await ResolveAsync(source, token).ConfigureAwait(false)).Repository;
                        access[source.Id] = new(Current(source, repository), false);
                    }
                    catch (DesignerNotFoundException)
                    {
                        access[source.Id] = new(null, false);
                    }
                    catch (DesignerSourceException error)
                    {
                        if (error.InnerException is WorkspaceProviderException { Failure: WorkspaceProviderFailure.InvalidMetadata } rejected)
                        {
                            diagnostics?.ProviderMetadataRejected(source.Id, source.Provider, rejected.Message);
                        }

                        access[source.Id] = new(null, true);
                    }
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Missing outcomes are treated as unavailable when the shared budget expires.
            diagnostics?.ProviderBudgetExpired("source access", access.Count, candidates.Length);
        }

        return new(access.Values.Select(item => item.Source).OfType<GitRepositorySource>().ToDictionary(source => source.Id),
            access.Count != candidates.Length || access.Values.Any(item => item.Unavailable));
    }

    /// <summary>
    /// Projects the current provider labels without changing the retained source.
    /// </summary>
    internal static GitRepositorySource Current(GitRepositorySource source, ResolvedHostedRepository resolved) => source with
    {
        ProviderOrganization = resolved.Identity.Organization,
        RepositoryName = resolved.Name,
        RepositoryLocator = resolved.Locator
    };

    private sealed record SourceAccess(GitRepositorySource? Source, bool Unavailable);

    /// <summary>
    /// Returns readable sources and whether a provider could not be checked.
    /// </summary>
    internal sealed record VisibleSources(Dictionary<Guid, GitRepositorySource> Sources, bool EvidenceUnavailable);
}
