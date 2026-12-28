using System.Text.Json;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Reads Azure DevOps objects using the admitted organization and native repository ID.
/// </summary>
internal sealed class AdoHostedGitProvider(HostedProviderHttp http) : IHostedGitProvider
{
    private const int MaximumRefPages = 8;

    /// <summary>
    /// Lists visible repositories across the projects of the approved Azure DevOps organization.
    /// </summary>
    public async Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken)
    {
        JsonElement payload = await http.JsonAsync(connection,
            Build(connection, "_apis/git/repositories", "/_apis/git/repositories", "includeHidden=false"), cancellationToken)
            .ConfigureAwait(false);
        return HostedGitJson.Array(payload, "value").Select(entry => ReadRepository(connection, entry)).ToArray();
    }


    /// <inheritdoc />
    public Task<ResolvedHostedRepository> FindAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken)
    {
        if (locator.Split('/') is not [string project, string repository] || !ValidSegment(project) || !ValidSegment(repository))
        {
            throw WorkspaceProviderException.Invalid("Use project/repository for Azure DevOps.");
        }

        HostedProviderRoute route = Build(connection, $"{Uri.EscapeDataString(project)}/_apis/git/repositories/{Uri.EscapeDataString(repository)}",
            "/{project}/_apis/git/repositories/{repository}");
        return ReadRepositoryAsync(connection, route, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> FindByIdAsync(WorkspaceProviderConnection connection, string repositoryId, CancellationToken cancellationToken) =>
        ReadRepositoryAsync(connection, RepositoryRoute(connection, repositoryId), cancellationToken);

    /// <inheritdoc />
    public async Task VerifyReadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, CancellationToken cancellationToken)
    {
        JsonElement result = await http.JsonAsync(connection, RepositoryRoute(connection, repository.Identity.NativeRepositoryId, "/refs", "$top=1", "/refs"),
            cancellationToken).ConfigureAwait(false);
        _ = HostedGitJson.Array(result, "value");
    }

    /// <summary>
    /// Supplies the project-qualified browser page and the organization-relative alias Azure Repos can return.
    /// </summary>
    public HostedRepositoryBrowserAddress BrowserAddress(WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =>
        new(connection.ServiceUrl, repository.CloneUrl, new Uri(connection.ServiceUrl, $"_git/{Uri.EscapeDataString(repository.Name)}"));

    /// <summary>
    /// Confirms the Azure Repos commit by native repository ID and reads its optional browser URL.
    /// </summary>
    /// <inheritdoc />
    public async Task<HostedCommitMatch?> VerifyCommitAsync(WorkspaceProviderConnection connection, string nativeRepositoryId, string commit,
        CancellationToken cancellationToken)
    {
        HostedProviderRoute route = RepositoryRoute(connection, nativeRepositoryId, $"/commits/{commit}", template: "/commits/{sha}");
        JsonElement? response = await http.CommitJsonAsync(connection, route, cancellationToken).ConfigureAwait(false);
        if (response is not { } result)
        {
            return null;
        }

        HostedGitJson.RequireCommit(result, "commitId", commit, "Azure DevOps");
        return new HostedCommitMatch(HostedGitJson.ReadCommitUrl(result, "remoteUrl"));
    }

    /// <inheritdoc />
    public async Task ReadActivityAsync(WorkspaceProviderConnection connection, HostedRemoteIdentity repository, string branch,
        IReadOnlyList<GitObjectId> commits, HostedGitActivity activity, CancellationToken cancellationToken)
    {
        if (repository.Locator.Split('/') is not [string project, string name] || !ValidSegment(project) || !ValidSegment(name)
            || !Guid.TryParseExact(repository.Identity.NativeRepositoryId, "D", out Guid repositoryId) || repositoryId == Guid.Empty)
        {
            throw WorkspaceProviderException.InvalidMetadata("The verified Azure DevOps repository identity is invalid.");
        }

        string reference = "refs/heads/" + branch;
        // Bound both the exact-ID URI and the association response. Each batch can finish independently.
        await activity.ReadEachAsync(commits.Chunk(5), async (batch, token) =>
        {
            GitObjectId[] verified = await ReadActivityCommitsAsync(connection, repository.Identity.NativeRepositoryId, batch, activity, token)
                .ConfigureAwait(false);
            if (verified.Length == 0)
            {
                return;
            }

            JsonElement response = await http.QueryCommitPullRequestsAsync(connection, project, repositoryId, verified, token)
                .ConfigureAwait(false);
            JsonElement[] results = [.. HostedGitJson.Array(response, "results")];
            if (results is not [{ ValueKind: JsonValueKind.Object } merges, { ValueKind: JsonValueKind.Object } contains])
            {
                throw WorkspaceProviderException.InvalidMetadata("Azure DevOps returned incomplete pull request query results.");
            }

            foreach (GitObjectId commit in verified)
            {
                try
                {
                    int[] numbers = MatchingNumbers(merges, commit.Value, repositoryId, reference);
                    if (numbers.Length == 0)
                    {
                        numbers = MatchingNumbers(contains, commit.Value, repositoryId, reference);
                    }

                    if (numbers is [int single])
                    {
                        activity.RecordCommit(commit.Value, single);
                    }
                }
                catch (WorkspaceProviderException)
                {
                    // A malformed association suppresses only that commit's pull request.
                    token.ThrowIfCancellationRequested();
                    activity.MarkIncomplete();
                }
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<GitObjectId[]> ReadActivityCommitsAsync(WorkspaceProviderConnection connection, string repositoryId,
        GitObjectId[] batch, HostedGitActivity activity, CancellationToken cancellationToken)
    {
        string ids = Uri.EscapeDataString(string.Join(',', batch.Select(commit => commit.Value)));
        HostedProviderRoute route = RepositoryRoute(connection, repositoryId, "/commits", $"searchCriteria.ids={ids}", "/commits");
        (JsonElement response, string[] continuations) = await http.JsonPageAsync(connection, route, cancellationToken).ConfigureAwait(false);
        if (continuations is not ([] or [""]))
        {
            activity.MarkIncomplete();
        }

        var observed = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement item in HostedGitJson.Array(response, "value"))
        {
            try
            {
                string hash = HostedGitJson.ObjectId(item, "commitId");
                if (batch.Any(commit => commit.Value == hash))
                {
                    observed.Add(hash);
                    activity.RecordCommit(hash);
                }
                else
                {
                    activity.MarkIncomplete();
                }
            }
            catch (WorkspaceProviderException)
            {
                activity.MarkIncomplete();
            }
        }

        return batch.Where(commit => observed.Contains(commit.Value)).ToArray();
    }

    private static int[] MatchingNumbers(JsonElement results, string commit, Guid repositoryId, string reference)
    {
        if (!results.TryGetProperty(commit, out JsonElement pulls))
        {
            return [];
        }

        return HostedGitJson.Array(pulls)
            .Where(pull => HostedGitJson.Text(pull, "status") == "completed" && HostedGitJson.Text(pull, "targetRefName") == reference
                && Guid.TryParse(HostedGitJson.Text(HostedGitJson.Member(pull, "repository"), "id"), out Guid targetId)
                && targetId == repositoryId)
            .Select(ReadPullRequestNumber).Distinct().ToArray();
    }

    private static int ReadPullRequestNumber(JsonElement pull)
    {
        JsonElement id = HostedGitJson.Member(pull, "pullRequestId");
        return id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out int number) && number > 0
            ? number : throw WorkspaceProviderException.InvalidMetadata("Azure DevOps returned an invalid pull request ID.");
    }

    /// <inheritdoc />
    public async Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string reference,
        CancellationToken cancellationToken)
    {
        string filter = $"filter={Uri.EscapeDataString(reference["refs/".Length..])}&$top=1000";
        string id = repository.Identity.NativeRepositoryId;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string query = filter;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (JsonElement result, string[] continuations) = await ReadRefPageAsync(connection, id, query,
                seen.Count > 0, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            JsonElement match = HostedGitJson.Array(result, "value").FirstOrDefault(refItem =>
                HostedGitJson.Text(refItem, "name") == reference);
            if (match.ValueKind != JsonValueKind.Undefined)
            {
                return HostedGitJson.ObjectId(match, "objectId");
            }

            if (continuations is [] or [""])
            {
                throw WorkspaceProviderException.NotFound("Azure DevOps did not return the selected branch.");
            }

            if (seen.Count == MaximumRefPages - 1 || continuations is not [string token] || string.IsNullOrWhiteSpace(token) || !seen.Add(token))
            {
                throw WorkspaceProviderException.Unavailable("Azure DevOps did not complete the search for the selected branch.");
            }

            query = filter + $"&continuationToken={Uri.EscapeDataString(token)}";
        }
    }

    private async Task<(JsonElement Value, string[] Continuations)> ReadRefPageAsync(WorkspaceProviderConnection connection,
        string id, string query, bool isContinuation, CancellationToken cancellationToken)
    {
        try
        {
            return await http.JsonPageAsync(connection, RepositoryRoute(connection, id, "/refs", query, "/refs"), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (WorkspaceProviderException error) when (isContinuation && error.Failure == WorkspaceProviderFailure.NotFound)
        {
            throw WorkspaceProviderException.Unavailable("Azure DevOps did not complete the search for the selected branch.");
        }
    }

    /// <inheritdoc />
    public async Task<GitFileAtCommit> ReadFileAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        string path, int sizeLimit, GitObjectMemo objects, CancellationToken cancellationToken)
    {
        // Azure DevOps resolves a path in one request, so there is no shared object to remember.
        string id = repository.Identity.NativeRepositoryId;
        string encoded = Uri.EscapeDataString("/" + path);
        string version = $"versionDescriptor.version={commit}&versionDescriptor.versionType=commit";
        JsonElement item = await http.JsonAsync(connection, RepositoryRoute(connection, id, "/items", $"path={encoded}&{version}", "/items"),
            cancellationToken).ConfigureAwait(false);
        if (HostedGitJson.Text(item, "path") != "/" + path || HostedGitJson.Text(item, "gitObjectType") != "blob"
            || HostedGitJson.Flag(item, "isSymLink"))
        {
            throw WorkspaceProviderException.Invalid("The selected path must name a regular file at the inspected commit.");
        }

        string blob = HostedGitJson.ObjectId(item, "objectId");
        byte[] content = await http.BlobAsync(connection, RepositoryRoute(connection, id, $"/blobs/{blob}", "resolveLfs=false", "/blobs/{sha}"),
            "application/octet-stream", sizeLimit, cancellationToken).ConfigureAwait(false);
        string query = $"searchCriteria.itemPath={encoded}&searchCriteria.itemVersion.version={commit}&searchCriteria.itemVersion.versionType=commit"
            + "&searchCriteria.historyMode=simplifiedHistory&$top=1";
        JsonElement history = await http.JsonAsync(connection, RepositoryRoute(connection, id, "/commits", query, "/commits"), cancellationToken).ConfigureAwait(false);
        return new(content, HostedGitJson.ObjectId(HostedGitJson.First(HostedGitJson.Member(history, "value")), "commitId"));
    }

    private async Task<ResolvedHostedRepository> ReadRepositoryAsync(WorkspaceProviderConnection connection, HostedProviderRoute route, CancellationToken cancellationToken)
    {
        JsonElement payload = await http.JsonAsync(connection, route, cancellationToken).ConfigureAwait(false);
        return ReadRepository(connection, payload);
    }

    private static ResolvedHostedRepository ReadRepository(WorkspaceProviderConnection connection, JsonElement payload)
    {
        string project = HostedGitJson.Text(HostedGitJson.Member(payload, "project"), "name");
        string name = HostedGitJson.Text(payload, "name");
        if (!Guid.TryParse(HostedGitJson.Text(payload, "id"), out Guid id) || id == Guid.Empty || !ValidSegment(project) || !ValidSegment(name))
        {
            throw WorkspaceProviderException.InvalidMetadata("Azure DevOps returned an invalid repository identity.");
        }

        return new(new("ado", connection.ServiceUrl.AbsoluteUri.TrimEnd('/'), id.ToString("D")), $"{project}/{name}", name,
            new Uri(connection.ServiceUrl, $"{Uri.EscapeDataString(project)}/_git/{Uri.EscapeDataString(name)}"));
    }

    private static HostedProviderRoute RepositoryRoute(WorkspaceProviderConnection connection, string id, string suffix = "",
        string query = "", string template = "") =>
        Guid.TryParseExact(id, "D", out Guid native) && native != Guid.Empty
            ? Build(connection, $"_apis/git/repositories/{native:D}{suffix}", "/_apis/git/repositories/{id}" + template, query)
            : throw WorkspaceProviderException.Unavailable("The retained Azure DevOps repository identity is invalid.");

    private static HostedProviderRoute Build(WorkspaceProviderConnection connection, string path, string template, string query = "") =>
        new(new Uri(connection.ServiceUrl, $"{path}?api-version=7.1&{query}"), "/{organization}" + template);

    /// <summary>
    /// Admits a decoded project or repository name as one route segment.
    /// </summary>
    internal static bool ValidSegment(string value) => !string.IsNullOrWhiteSpace(value) && value is not ("." or "..")
        && !value.Any(character => char.IsControl(character) || character is '/' or '\\');
}
