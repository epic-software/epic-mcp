using System.Globalization;
using Epic.Connectors.GitHub.Issues.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.Rest;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.GitHub.Issues;

/// <summary>
/// Opens issues in a GitHub repository, after proving which repository it writes to and who can read it.
/// </summary>
/// <remarks>
/// GitHub has no idempotency key for a new issue, so the issue is sent once and never repeated. Whoever calls
/// this service keeps its own record of the attempt.
/// </remarks>
internal sealed class GitHubIssueService : IRepositoryIssueService
{
    // GitHub refuses a longer title or text with a validation error; these limits refuse it before a request.
    private const int MaximumTitleLength = 256;
    private const int MaximumBodyLength = 65536;

    private readonly GitHubRestClient _rest;

    /// <summary>
    /// Shares the REST client with the connector's other operations.
    /// </summary>
    internal GitHubIssueService(GitHubRestClient rest)
    {
        ArgumentNullException.ThrowIfNull(rest);

        _rest = rest;
    }

    /// <inheritdoc />
    public Task<IssueTargetDto> ResolveTargetAsync(string origin, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ReadTargetAsync(GitHubRepositoryAddress.Require(origin), null, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IssueTargetDto> GetTargetAsync(string origin, ProviderRepositoryDto repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        cancellationToken.ThrowIfCancellationRequested();

        var address = GitHubRepositoryAddress.Require(origin);
        RequireRepositoryOf(address, repository);

        return await ReadTargetAsync(address, repository, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<IssueReferenceDto> CreateAsync(
        string origin,
        ProviderRepositoryDto repository,
        RepositoryVisibility confirmedVisibility,
        IssueDraftDto draft,
        CancellationToken cancellationToken) => _rest.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(draft);
        cancellationToken.ThrowIfCancellationRequested();

        var address = GitHubRepositoryAddress.Require(origin);
        RequireRepositoryOf(address, repository);
        RequireSendable(draft);

        IssueTargetDto target = await ReadTargetAsync(address, repository, cancellationToken).ConfigureAwait(false);

        if (!target.AcceptsIssues)
        {
            throw new PullRequestAccessException(
                "This GitHub repository takes no issues: they are switched off or the repository is archived.",
                PullRequestFailureKind.UnsupportedOperation);
        }

        if (target.Visibility != confirmedVisibility)
        {
            throw new PullRequestAccessException(
                "The GitHub repository has another visibility than the confirmed one. Reload before opening the issue.",
                PullRequestFailureKind.StaleRevision);
        }

        IssueDto created = await _rest.WriteAsync(
            HttpMethod.Post,
            GitHubRoutes.Issues(address),
            ProviderAccessKind.Issue,
            new IssueBody(draft.Title, draft.Body),
            GitHubRestJsonContext.Default.IssueBody,
            GitHubRestJsonContext.Default.IssueDto,
            cancellationToken).ConfigureAwait(false);

        return ReadCreated(created, address, repository);
    }, cancellationToken);

    /// <summary>
    /// Reads the repository behind the origin and proves that it is the repository the caller named. A renamed
    /// repository whose old name was taken by another one fails here, before anything is written.
    /// </summary>
    private async Task<IssueTargetDto> ReadTargetAsync(
        GitHubRepositoryAddress address,
        ProviderRepositoryDto? repository,
        CancellationToken cancellationToken)
    {
        // Who the repository is and who can read it is metadata. Reading it asks for no right to write.
        IssueRepositoryDto observed = await _rest.GetAsync(
            GitHubRoutes.RepositoryRoot(address),
            ProviderAccessKind.Discover,
            GitHubRestJsonContext.Default.IssueRepositoryDto,
            cancellationToken).ConfigureAwait(false);
        IssueTargetDto target = IssueTargetMapping.Map(observed);

        if (!string.Equals(target.WebUrl.AbsolutePath.Trim('/'), address.Owner + "/" + address.Repository, StringComparison.OrdinalIgnoreCase)
            || target.Repository.Organization != address.OrganizationUrl
            || (repository is not null && target.Repository != repository))
        {
            throw new PullRequestAccessException(
                "GitHub returned a different repository.",
                PullRequestFailureKind.IdentityMismatch);
        }

        return target;
    }

    /// <summary>
    /// Rejects an identity that cannot name a repository of this origin, before credentials are read.
    /// </summary>
    private static void RequireRepositoryOf(GitHubRepositoryAddress address, ProviderRepositoryDto repository)
    {
        if (repository.Provider != GitHubRepositoryAddress.ProviderName
            || !long.TryParse(
                repository.NativeRepositoryId,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out long repositoryId)
            || repositoryId <= 0)
        {
            throw new PullRequestAccessException(
                "Choose a valid GitHub repository.",
                PullRequestFailureKind.Validation);
        }

        // A well-formed identity of another owner is not invalid input: it names a repository this checkout is not.
        if (repository.Organization != address.OrganizationUrl)
        {
            throw new PullRequestAccessException(
                "The selected repository belongs to another owner.",
                PullRequestFailureKind.IdentityMismatch);
        }
    }

    private static void RequireSendable(IssueDraftDto draft)
    {
        if (draft.Title.Length > MaximumTitleLength)
        {
            throw new PullRequestAccessException(
                string.Create(CultureInfo.InvariantCulture, $"A GitHub issue title holds at most {MaximumTitleLength} characters."),
                PullRequestFailureKind.Validation);
        }

        if (draft.Body.Length > MaximumBodyLength)
        {
            throw new PullRequestAccessException(
                string.Create(CultureInfo.InvariantCulture, $"A GitHub issue text holds at most {MaximumBodyLength} characters."),
                PullRequestFailureKind.Validation);
        }
    }

    /// <summary>
    /// Reads the receipt of an issue GitHub just created. The write happened, so a receipt that names no
    /// issue, another repository or a page outside github.com says so.
    /// </summary>
    private static IssueReferenceDto ReadCreated(IssueDto created, GitHubRepositoryAddress address, ProviderRepositoryDto repository)
    {
        bool isInRepository = created.RepositoryUrl.IsAbsoluteUri
            && string.Equals(
                created.RepositoryUrl.AbsoluteUri,
                GitHubRoutes.Absolute(GitHubRoutes.RepositoryRoot(address)),
                StringComparison.OrdinalIgnoreCase);

        if (created.Id <= 0 || created.Number <= 0 || !isInRepository || !IssueTargetMapping.IsGitHubPage(created.HtmlUrl))
        {
            throw GitHubFailure.InvalidResponse(isWrite: true);
        }

        return new IssueReferenceDto(
            Repository: repository,
            Number: created.Number,
            IssueId: created.Id.ToString(CultureInfo.InvariantCulture),
            WebUrl: created.HtmlUrl);
    }
}
