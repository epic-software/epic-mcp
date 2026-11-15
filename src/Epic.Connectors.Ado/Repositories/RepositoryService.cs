using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.Common;

namespace Epic.Connectors.Ado.Repositories;

/// <summary>
/// Reads repositories through the Azure DevOps Git client.
/// </summary>
public sealed class RepositoryService : IRepositoryService
{
    private readonly GitHttpClient? _suppliedGit;
    private readonly Func<CancellationToken, ValueTask<Uri?>>? _readOrganization;
    private readonly Func<string?>? _readToken;

    /// <summary>
    /// Borrows an existing SDK client when discovery runs inside an authenticated session.
    /// </summary>
    public RepositoryService(GitHttpClient gitClient) => _suppliedGit = gitClient ?? throw new ArgumentNullException(nameof(gitClient));

    /// <summary>
    /// Resolves credentials only when the selected project is actually browsed.
    /// </summary>
    public RepositoryService(Func<CancellationToken, ValueTask<Uri?>> readOrganization, Func<string?> readToken)
    {
        _readOrganization = readOrganization ?? throw new ArgumentNullException(nameof(readOrganization));
        _readToken = readToken ?? throw new ArgumentNullException(nameof(readToken));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RepositoryInfoDto>> ListAsync(string project, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        try
        {
            using AdoConnection? connection = _suppliedGit is null ? await OpenAsync(cancellationToken) : null;
            GitHttpClient git = _suppliedGit ?? await connection!.GetClientAsync<GitHttpClient>(cancellationToken);
            List<GitRepository> repositories = await git.GetRepositoriesAsync(project, cancellationToken: cancellationToken);
            return repositories.Select(repository => new RepositoryInfoDto(repository.Id.ToString("D"), repository.Name,
                repository.DefaultBranch is null ? null : GitRefs.BranchName(repository.DefaultBranch), new Uri(repository.WebUrl))).ToArray();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (UriFormatException)
        {
            throw new PullRequestAccessException("Azure DevOps returned an invalid repository address.", PullRequestFailureKind.InvalidResponse);
        }
        catch (Exception error) when (error is VssServiceException or HttpRequestException or OperationCanceledException)
        {
            throw new PullRequestAccessException("Could not discover Azure DevOps repositories. Check project and code read access.");
        }
    }

    private async Task<AdoConnection> OpenAsync(CancellationToken token)
    {
        Uri configured = await _readOrganization!(token) ?? throw new PullRequestAccessException("Configure the Azure DevOps organization before browsing repositories.");
        if (!AdoOrganizationUrl.TryCreate(configured, out AdoOrganizationUrl? organization))
        {
            throw new PullRequestAccessException("The configured organization is not an Azure DevOps Services URL.", PullRequestFailureKind.Validation);
        }

        var secret = _readToken!();
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new PullRequestAccessException("Set EPIC_ADO_PAT before browsing repositories.", PullRequestFailureKind.MissingCredentials);
        }

        return new(organization, secret);
    }
}
