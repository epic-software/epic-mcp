using Microsoft.TeamFoundation.SourceControl.WebApi;
using Epic.Reviews.Contracts.Repositories;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.VisualStudio.Services.Common;

namespace Epic.Connectors.Ado.Repositories;

/// <summary>
/// Reads repositories through the Azure DevOps Git client.
/// </summary>
public sealed class RepositoryService : IRepositoryService
{
    private readonly GitHttpClient? suppliedGit;
    private readonly Func<CancellationToken, ValueTask<Uri?>>? readOrganization;
    private readonly Func<string?>? readToken;

    /// <summary>
    /// Borrows an existing SDK client when discovery runs inside an authenticated session.
    /// </summary>
    public RepositoryService(GitHttpClient gitClient) => suppliedGit = gitClient ?? throw new ArgumentNullException(nameof(gitClient));

    /// <summary>
    /// Resolves credentials only when the selected project is actually browsed.
    /// </summary>
    public RepositoryService(Func<CancellationToken, ValueTask<Uri?>> readOrganization, Func<string?> readToken)
    {
        this.readOrganization = readOrganization ?? throw new ArgumentNullException(nameof(readOrganization));
        this.readToken = readToken ?? throw new ArgumentNullException(nameof(readToken));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RepositoryInfoDto>> ListAsync(string project, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        try
        {
            using var connection = suppliedGit is null ? await OpenAsync(cancellationToken) : null;
            var git = suppliedGit ?? await connection!.GetClientAsync<GitHttpClient>(cancellationToken);
            var repositories = await git.GetRepositoriesAsync(project, cancellationToken: cancellationToken);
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
        var organization = await readOrganization!(token) ?? throw new PullRequestAccessException("Configure the Azure DevOps organization before browsing repositories.");
        if (!organization.IsAbsoluteUri || organization.Scheme != Uri.UriSchemeHttps || !organization.IsDefaultPort ||
            organization.UserInfo.Length != 0 || organization.Query.Length != 0 || organization.Fragment.Length != 0 ||
            AdoRepositoryAddress.Parse(organization.AbsoluteUri.TrimEnd('/') + "/discovery/_git/repository") is null)
            throw new ArgumentException("Choose an Azure DevOps organization URL.");
        var secret = readToken!();
        if (string.IsNullOrWhiteSpace(secret)) throw new PullRequestAccessException("Set EPIC_ADO_PAT before browsing repositories.", PullRequestFailureKind.MissingCredentials);
        return new(organization, secret);
    }
}
