using Epic.Providers.Contracts.PullRequests;
using System.Globalization;
using Microsoft.TeamFoundation.Policy.WebApi;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Ado.Connector.PullRequests;

/// <summary>
/// Reads provider observations and evidence for the registered repository origin.
/// </summary>
public sealed class AdoPullRequestQueryService(Func<CancellationToken, Uri?> readConfiguredOrganization, Func<string?> readToken)
    : IPullRequestProviderQueryService
{
    /// <inheritdoc />
    public bool CanHandleOrigin(string origin) => AdoRepositoryAddress.Parse(origin) is not null;

    /// <inheritdoc />
    public async Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken cancellationToken)
    {
        var address = Address(origin, cancellationToken);
        using var connection = Open(address);
        var service = await ConnectGitAsync(connection, cancellationToken);
        try
        {
            var pulls = await service.ListAsync(address.Project, address.Repository, cancellationToken);
            var observed = DateTimeOffset.UtcNow;
            return pulls.Select(pull => Preview(address, pull, observed)).ToArray();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { throw new PullRequestAccessException("Could not list Azure DevOps pull requests. Check the organization and code read access."); }
    }

    /// <inheritdoc />
    public async Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        var number = Number(identity, cancellationToken);
        var address = Address(origin, cancellationToken);
        using var connection = Open(address);
        var service = await ConnectGitAsync(connection, cancellationToken);
        try
        {
            var preview = Preview(address, await service.ReadAsync(address.Project, address.Repository, number, cancellationToken), DateTimeOffset.UtcNow);
            Match(identity, preview.Observation);
            return preview;
        }
        catch (PullRequestAccessException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { throw new PullRequestAccessException("Could not read the selected Azure DevOps pull request. Check that it exists and code read access is available."); }
    }

    /// <inheritdoc />
    public async Task<(PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence)> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        var number = Number(identity, cancellationToken);
        var address = Address(origin, cancellationToken);
        using var connection = Open(address);
        var service = await ConnectGitAsync(connection, cancellationToken);
        try
        {
            var detail = await service.GetAsync(address.Project, address.Repository, number, cancellationToken);
            var pull = Match(identity, Observation(address, detail.Summary, DateTimeOffset.UtcNow));
            return (pull, new(detail.Summary.CreatedBy, detail.Summary.SourceBranch, detail.Summary.TargetBranch, detail.Summary.Description, detail.Summary.MergeStatus,
                detail.Commits.Select(x => new PullRequestCommitDto(x.Id, x.Author, x.Comment)).ToArray(),
                detail.Changes.Select(x => new PullRequestChangeDto(x.Path, x.ChangeType, x.AddedLines, x.ModifiedLines, x.RemovedLines,
                    pull.WebUrl!.AbsoluteUri + "?_a=files&path=" + Uri.EscapeDataString(x.Path))).ToArray(),
                detail.Summary.Reviewers.Select(x => new PullRequestReviewerDto(x.DisplayName, x.IsRequired, (int)x.Vote)).ToArray(),
                detail.Policies.Select(x => new PullRequestPolicyDto(x.Name, x.Status, x.IsBlocking)).ToArray(),
                detail.Threads.Active, detail.Threads.Resolved, detail.Threads.CommentCount, detail.RequiredApprovals));
        }
        catch (PullRequestAccessException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { throw new PullRequestAccessException("Could not load pull request details from Azure DevOps. Check code and policy read access."); }
    }

    private static int Number(PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        const string prefix = "number:";
        if (identity.Repository.Provider != "ado" || !identity.Reference.StartsWith(prefix, StringComparison.Ordinal) ||
            !int.TryParse(identity.Reference.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0)
            throw new PullRequestAccessException("Choose a valid Azure DevOps pull request.");
        return number;
    }

    private static PullRequestSnapshotDto Match(PullRequestLocatorDto identity, PullRequestSnapshotDto observation) =>
        observation.Identity == identity ? observation : throw new PullRequestAccessException("The provider returned a different pull request.");

    private AdoRepositoryAddress Address(string origin, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var address = AdoRepositoryAddress.Parse(origin)
            ?? throw new PullRequestAccessException("This checkout needs an Azure DevOps origin remote to list pull requests.");
        var organization = readConfiguredOrganization(cancellationToken);
        if (organization is not null && AdoRepositoryAddress.OrganizationKey(organization) != AdoRepositoryAddress.OrganizationKey(address.OrganizationUrl))
            throw new PullRequestAccessException("The checkout's Azure DevOps organization differs from Settings.");
        return address;
    }

    private AdoConnection Open(AdoRepositoryAddress address)
    {
        var token = readToken();
        if (string.IsNullOrWhiteSpace(token)) throw new PullRequestAccessException("Set EPIC_ADO_PAT on the Epic host with Azure DevOps code read access.");
        try { return new AdoConnection(address.OrganizationUrl, token); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { throw ConnectionFailure(); }
    }

    private static async Task<IPullRequestService> ConnectGitAsync(AdoConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            return new PullRequestService(await connection.GetClientAsync<GitHttpClient>(cancellationToken),
                connection.GetClientAsync<PolicyHttpClient>);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { throw ConnectionFailure(); }
    }

    private static PullRequestAccessException ConnectionFailure() =>
        new("Could not connect to Azure DevOps. Check EPIC_ADO_PAT and organization access.");

    /// <summary>Preserves provider text for the overview without an additional detail request.</summary>
    internal static PullRequestPreviewDto Preview(AdoRepositoryAddress address, PullRequestInfo pull, DateTimeOffset observed) =>
        new(Observation(address, pull, observed), pull.Description);

    private static PullRequestSnapshotDto Observation(AdoRepositoryAddress address, PullRequestInfo pull, DateTimeOffset observed)
    {
        var organization = AdoRepositoryAddress.OrganizationKey(address.OrganizationUrl);
        return new(new("ado", organization, pull.RepositoryId.ToString("D")),
            pull.Number, null, pull.SourceRepositoryId is { } source ? new("ado", organization, source.ToString("D")) : null,
            "refs/heads/" + pull.SourceBranch, "refs/heads/" + pull.TargetBranch, pull.Title, pull.Status, pull.IsDraft,
            pull.CreatedBy, pull.CreatedAtUtc, pull.ClosedAtUtc, new Uri(address.OrganizationUrl.AbsoluteUri.TrimEnd('/') + "/"
                + Uri.EscapeDataString(address.Project) + "/_git/" + Uri.EscapeDataString(address.Repository) + "/pullrequest/" + pull.Number), observed);
    }
}
