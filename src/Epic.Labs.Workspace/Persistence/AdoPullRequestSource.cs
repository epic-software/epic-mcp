using System.ComponentModel;
using System.Diagnostics;
using Epic.Ado.Connector;
using Epic.Ado.Connector.PullRequests;
using Epic.Domain.Reviews.PullRequest;

namespace Epic.Labs.Workspace.Persistence;

/// <summary>Reads through the existing connector without changing the user's checkout.</summary>
internal sealed class AdoPullRequestSource(ISettingsStore settings) : IRepositoryPullRequestSource
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<PullRequest>> ListAsync(string? checkoutPath, CancellationToken cancellationToken)
    {
        var address = await AddressAsync(checkoutPath, cancellationToken);
        using var connection = await ConnectAsync(address, cancellationToken);
        try
        {
            var pulls = await connection.PullRequests.ListAsync(address.Project, address.Repository, cancellationToken);
            var observed = DateTimeOffset.UtcNow;
            return pulls.Select(pull => Observation(address, pull, observed)).ToArray();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { throw new PullRequestAccessException("Could not list Azure DevOps pull requests. Check the organization and code read access."); }
    }

    /// <inheritdoc/>
    public async Task<PullRequest> ReadAsync(string? checkoutPath, int number, CancellationToken cancellationToken)
    {
        var address = await AddressAsync(checkoutPath, cancellationToken);
        using var connection = await ConnectAsync(address, cancellationToken);
        try { return Observation(address, await connection.PullRequests.ReadAsync(address.Project, address.Repository, number, cancellationToken), DateTimeOffset.UtcNow); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { throw new PullRequestAccessException("Could not read the selected Azure DevOps pull request. Check that it exists and code read access is available."); }
    }

    /// <inheritdoc/>
    public async Task<PullRequestReviewDetails> ReadDetailAsync(string? checkoutPath, int number, CancellationToken cancellationToken)
    {
        var address = await AddressAsync(checkoutPath, cancellationToken);
        using var connection = await ConnectAsync(address, cancellationToken);
        try
        {
            var detail = await connection.PullRequests.GetAsync(address.Project, address.Repository, number, cancellationToken);
            var pull = Observation(address, detail.Summary, DateTimeOffset.UtcNow);
            return new(new(pull.Number, null, pull.Title, pull.Status, pull.IsDraft, pull.WebUrl?.AbsoluteUri, pull.ObservedAtUtc, true),
                detail.Summary.CreatedBy, detail.Summary.SourceBranch, detail.Summary.TargetBranch, detail.Summary.Description, detail.Summary.MergeStatus,
                detail.Commits.Select(x => new PullRequestReviewCommit(x.Id, x.Author, x.Comment)).ToArray(),
                detail.Changes.Select(x => new PullRequestReviewChange(x.Path, x.ChangeType, x.AddedLines, x.ModifiedLines, x.RemovedLines)).ToArray(),
                detail.Summary.Reviewers.Select(x => new PullRequestReviewReviewer(x.DisplayName, x.IsRequired, (int)x.Vote)).ToArray(),
                detail.Policies.Select(x => new PullRequestReviewPolicy(x.Name, x.Status, x.IsBlocking)).ToArray(),
                detail.Threads.Active, detail.Threads.Resolved, detail.RequiredApprovals);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { throw new PullRequestAccessException("Could not load pull request details from Azure DevOps. Check code and policy read access."); }
    }

    private async Task<AdoRepositoryAddress> AddressAsync(string? path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(path)) throw new PullRequestAccessException("This repository has no registered checkout.");
        // Git otherwise searches parent folders and can resolve another repository's origin.
        var marker = Path.Combine(path, ".git");
        if (!Directory.Exists(marker) && !File.Exists(marker))
            throw new PullRequestAccessException("This folder is not a Git repository root.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = path, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var argument in new[] { "remote", "get-url", "origin" }) start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start)!;
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
                await Task.WhenAll(output, error);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                if (!cancellationToken.IsCancellationRequested)
                    throw new PullRequestAccessException("Reading this checkout's Git origin timed out. Try again after checking Git.");
                throw;
            }
            await error;
            var remote = (await output).Trim();
            var address = process.ExitCode == 0 ? AdoRepositoryAddress.Parse(remote) : null;
            if (address is null) throw new PullRequestAccessException("This checkout needs an Azure DevOps origin remote to list pull requests.");
            var organization = settings.Read(cancellationToken).AzureDevOpsOrganizationUrl;
            if (organization is not null && !SameOrganization(organization, address.OrganizationUrl))
                throw new PullRequestAccessException("The checkout's Azure DevOps organization differs from Settings.");
            return address;
        }
        catch (Exception error) when (error is Win32Exception or DirectoryNotFoundException or InvalidOperationException)
        {
            throw new PullRequestAccessException("Could not read this checkout's Git origin. Check that Git and the checkout folder are available.");
        }
    }

    private static bool SameOrganization(Uri left, Uri right)
    {
        static string Key(Uri url) => url.Host.EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase)
            ? url.Host[..^".visualstudio.com".Length] : url.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase) ? Uri.UnescapeDataString(url.AbsolutePath.Trim('/')) : url.AbsoluteUri.TrimEnd('/');
        return Key(left).Equals(Key(right), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<AdoConnection> ConnectAsync(AdoRepositoryAddress address, CancellationToken cancellationToken)
    {
        var token = Environment.GetEnvironmentVariable("EPIC_ADO_PAT");
        if (string.IsNullOrWhiteSpace(token)) throw new PullRequestAccessException("Set EPIC_ADO_PAT on the Epic host with Azure DevOps code read access.");
        try { return await AdoConnection.ConnectAsync(address.OrganizationUrl, token, cancellationToken); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { throw new PullRequestAccessException("Could not connect to Azure DevOps. Check EPIC_ADO_PAT and organization access."); }
    }

    private static PullRequest Observation(AdoRepositoryAddress address, PullRequestInfo pull, DateTimeOffset observed) =>
        new(new("ado", address.OrganizationUrl.AbsoluteUri.TrimEnd('/'), pull.RepositoryId.ToString("D")),
            pull.Number, null, pull.SourceRepositoryId is { } source ? new("ado", address.OrganizationUrl.AbsoluteUri.TrimEnd('/'), source.ToString("D")) : null,
            "refs/heads/" + pull.SourceBranch, "refs/heads/" + pull.TargetBranch, pull.Title, pull.Status, pull.IsDraft,
            pull.CreatedBy, pull.CreatedAtUtc, pull.ClosedAtUtc, new Uri(address.OrganizationUrl.AbsoluteUri.TrimEnd('/') + "/"
                + Uri.EscapeDataString(address.Project) + "/_git/" + Uri.EscapeDataString(address.Repository) + "/pullrequest/" + pull.Number), observed);
}
