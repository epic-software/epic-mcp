using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Epic.Connectors.GitHub;
using Epic.Connectors.GitHub.Transport;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Reads GitHub objects by stable repository ID and follows only the requested tree path.
/// </summary>
internal sealed class GitHubHostedGitProvider(HostedProviderHttp http) : IHostedGitProvider
{
    private const int RepositoryPageSize = 100;
    private const int MaximumRepositoryPages = 100;
    private readonly GitHubAnonymousActivity _anonymous = new(http.Clock);

    /// <summary>
    /// Lists repositories visible to the workspace's approved GitHub credential.
    /// </summary>
    public async Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken)
    {
        var repositories = new Dictionary<string, ResolvedHostedRepository>(StringComparer.Ordinal);
        for (int page = 1; page <= MaximumRepositoryPages; page++)
        {
            // Build each page locally so a continuation cannot choose a different endpoint for the credential.
            HostedProviderRoute route = Route(string.Create(CultureInfo.InvariantCulture, $"user/repos?per_page={RepositoryPageSize}&page={page}"), "/user/repos");
            JsonElement payload = await ReadRepositoryPageAsync(connection, route, cancellationToken).ConfigureAwait(false);
            JsonElement.ArrayEnumerator entries = HostedGitJson.Array(payload);
            int previousCount = repositories.Count;
            foreach (JsonElement entry in entries)
            {
                ResolvedHostedRepository repository = ReadRepository(connection, entry);
                repositories.TryAdd(repository.Identity.NativeRepositoryId, repository);
            }

            if (payload.GetArrayLength() < RepositoryPageSize)
            {
                return repositories.Values.ToArray();
            }

            if (repositories.Count == previousCount)
            {
                break;
            }
        }

        throw WorkspaceProviderException.Unavailable("GitHub did not complete the repository list. Paste a repository URL to link it directly.");
    }

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> FindAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken) =>
        ReadRepositoryAsync(connection, LocatorRoute(locator), cancellationToken);

    /// <summary>
    /// Revalidates the live origin identity within the same allowance as the activity links.
    /// </summary>
    internal async Task<ResolvedHostedRepository> FindActivityRepositoryAsync(WorkspaceProviderConnection connection, string locator,
        CancellationToken cancellationToken)
    {
        HostedProviderRoute route = LocatorRoute(locator);
        JsonElement payload = (await ReadActivityRouteAsync(connection, route, http.WorkspaceCredential(connection),
            allowMissing: false, cancellationToken).ConfigureAwait(false))!.Value;
        return ReadRepository(connection, payload);
    }

    private static HostedProviderRoute LocatorRoute(string locator)
    {
        if (locator.Split('/') is not [string owner, string repository] ||
            !GitHubRepositoryAddress.TryParse($"https://github.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository)}", out GitHubRepositoryAddress? parsed))
        {
            throw WorkspaceProviderException.Invalid("Use owner/repository for GitHub.");
        }

        GitHubRoute route = GitHubRoutes.RepositoryRoot(parsed);
        return new(new Uri(GitHubRoutes.Absolute(route)), route.Template);
    }

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> FindByIdAsync(WorkspaceProviderConnection connection, string repositoryId, CancellationToken cancellationToken) =>
        ReadRepositoryAsync(connection, RepositoryRoute(repositoryId), cancellationToken);

    /// <inheritdoc />
    public async Task VerifyReadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, CancellationToken cancellationToken)
    {
        JsonElement result = await http.JsonAsync(connection, RepositoryRoute(repository.Identity.NativeRepositoryId, "/branches?per_page=1", "/branches"),
            cancellationToken).ConfigureAwait(false);
        _ = HostedGitJson.Array(result);
    }

    /// <summary>
    /// Supplies the browser page for the observed GitHub owner and repository.
    /// </summary>
    public HostedRepositoryBrowserAddress BrowserAddress(WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =>
        new(connection.ServiceUrl, new Uri(connection.ServiceUrl, repository.Locator), Alias: null);

    /// <summary>
    /// Confirms the GitHub commit by native repository ID and reads its optional browser URL.
    /// </summary>
    /// <inheritdoc />
    public async Task<HostedCommitMatch?> VerifyCommitAsync(WorkspaceProviderConnection connection, string nativeRepositoryId, string commit,
        CancellationToken cancellationToken)
    {
        JsonElement? response = await http.CommitJsonAsync(connection, CommitRoute(nativeRepositoryId, commit), cancellationToken)
            .ConfigureAwait(false);
        if (response is not { } result)
        {
            return null;
        }

        HostedGitJson.RequireCommit(result, "sha", commit, "GitHub");
        return new HostedCommitMatch(HostedGitJson.ReadCommitUrl(result, "html_url"));
    }

    /// <inheritdoc />
    public async Task ReadActivityAsync(WorkspaceProviderConnection connection, HostedRemoteIdentity repository, string branch,
        IReadOnlyList<GitObjectId> commits, HostedGitActivity activity, CancellationToken cancellationToken)
    {
        if (repository.Locator.Split('/') is not [string owner, string name]
            || !GitHubRepositoryAddress.TryParse($"https://github.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}", out GitHubRepositoryAddress? address)
            || !long.TryParse(repository.Identity.NativeRepositoryId, NumberStyles.None, CultureInfo.InvariantCulture, out long nativeId)
            || nativeId <= 0 || commits.Any(commit => commit.Value.Length != 40))
        {
            throw WorkspaceProviderException.InvalidMetadata("The verified GitHub repository or commit identity is invalid.");
        }

        ProviderCredential credential = http.WorkspaceCredential(connection);
        GitHubRoute root = GitHubRoutes.RepositoryRoot(address);
        if (!credential.IsAnonymous)
        {
            await ReadActivityCoreAsync(root, nativeId, branch, commits, activity, ReadAuthenticatedAsync, null, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await _anonymous.ReadAsync(connection, repository, branch, commits, activity, (observations, token) =>
            ReadActivityCoreAsync(root, nativeId, branch, commits, activity, ReadAnonymousAsync, observations, token), cancellationToken)
            .ConfigureAwait(false);

        Task<JsonElement?> ReadAuthenticatedAsync(HostedProviderRoute route, bool allowMissing, CancellationToken token) =>
            ReadActivityRouteAsync(connection, route, http.WorkspaceCredential(connection), allowMissing, token);

        Task<JsonElement?> ReadAnonymousAsync(HostedProviderRoute route, bool allowMissing, CancellationToken token) =>
            ReadActivityRouteAsync(connection, route, credential, allowMissing, token);
    }

    private Task<JsonElement?> ReadActivityRouteAsync(WorkspaceProviderConnection connection, HostedProviderRoute route,
        ProviderCredential credential, bool allowMissing, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (credential.IsAnonymous)
        {
            _anonymous.ReserveRequest();
            route = route with { AnonymousActivity = _anonymous };
        }

        return http.GitHubActivityJsonAsync(connection, route, credential, allowMissing, cancellationToken);
    }

    private delegate Task<JsonElement?> ActivityRead(HostedProviderRoute route, bool allowMissing, CancellationToken cancellationToken);

    private static async Task ReadActivityCoreAsync(GitHubRoute root, long nativeId, string branch, IReadOnlyList<GitObjectId> commits,
        HostedGitActivity activity, ActivityRead read, GitHubAnonymousActivity.Observations? observations, CancellationToken cancellationToken)
    {
        const int PageSize = 10;
        const int ExactFallbackLimit = 3;
        GitObjectId[] pending = commits.Where(commit => observations?.Completed.Contains(commit.Value) != true).ToArray();
        if (pending.Length == 0)
        {
            return;
        }

        string repositoryId = nativeId.ToString(CultureInfo.InvariantCulture);
        var checkedAssociations = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        var malformedAssociations = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        var absent = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        try
        {
            // GitHub reserves forty-character hex ref names, so this path identifies only the requested commit.
            Task associations = activity.ReadEachAsync(pending, async (commit, token) =>
            {
                HostedProviderRoute route = Route($"{root.Path}/commits/{commit.Value}/pulls?per_page={PageSize}", root.Template + "/commits/{sha}/pulls");
                JsonElement response = (await read(route, false, token).ConfigureAwait(false))!.Value;
                JsonElement.ArrayEnumerator entries = HostedGitJson.Array(response);
                // A full page may conceal another qualifying pull request.
                if (response.GetArrayLength() >= PageSize)
                {
                    return;
                }

                int[] numbers;
                try
                {
                    // Validate all eligible entries even after uniqueness has already been lost.
                    numbers = entries.Where(pull => IsMergedInto(pull, branch, nativeId))
                        .Select(RequiredPullRequestNumber).Distinct().ToArray();
                }
                catch (WorkspaceProviderException)
                {
                    token.ThrowIfCancellationRequested();
                    malformedAssociations.TryAdd(commit.Value, 0);
                    return;
                }
                if (numbers is [int single])
                {
                    activity.RecordCommit(commit.Value, single);
                }

                checkedAssociations.TryAdd(commit.Value, 0);
            }, cancellationToken, _ => { });
            Task history = pending.Count(commit => !activity.HasCommit(commit.Value)) > 1
                ? VerifyActivityHistoryAsync(repositoryId, commits, activity, read, cancellationToken)
                : Task.CompletedTask;
            await Task.WhenAll(associations, history).ConfigureAwait(false);

            GitObjectId[] unverified = pending.Where(commit => !activity.HasCommit(commit.Value)).ToArray();
            if (unverified.Length > ExactFallbackLimit)
            {
                activity.MarkIncomplete();
            }

            await activity.ReadEachAsync(unverified.Take(ExactFallbackLimit), async (commit, token) =>
            {
                JsonElement? response = await read(CommitRoute(repositoryId, commit.Value), true, token).ConfigureAwait(false);
                if (response is { } result)
                {
                    HostedGitJson.RequireCommit(result, "sha", commit.Value, "GitHub");
                    activity.RecordCommit(commit.Value);
                }
                else
                {
                    absent.TryAdd(commit.Value, 0);
                }
            }, cancellationToken).ConfigureAwait(false);

            // A missing commit can return an error from the association endpoint. It needs no PR after an exact miss.
            if (!malformedAssociations.IsEmpty
                || pending.Any(commit => !absent.ContainsKey(commit.Value) && !checkedAssociations.ContainsKey(commit.Value)))
            {
                activity.MarkIncomplete();
            }
        }
        finally
        {
            if (observations is not null)
            {
                observations.Completed.UnionWith(absent.Keys.Where(sha => !malformedAssociations.ContainsKey(sha)));
                observations.Completed.UnionWith(checkedAssociations.Keys.Where(activity.HasCommit));
            }
        }
    }

    private static int RequiredPullRequestNumber(JsonElement pull)
    {
        JsonElement id = HostedGitJson.Member(pull, "number");
        return id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out int number) && number > 0
            ? number : throw WorkspaceProviderException.InvalidMetadata("GitHub returned an invalid pull request number.");
    }

    private static async Task VerifyActivityHistoryAsync(string nativeId, IReadOnlyList<GitObjectId> commits, HostedGitActivity activity,
        ActivityRead read, CancellationToken cancellationToken)
    {
        try
        {
            // The provider may include side-branch commits. Only a returned, displayed SHA proves visibility.
            var wanted = commits.Select(commit => commit.Value).ToHashSet(StringComparer.Ordinal);
            HostedProviderRoute route = RepositoryRoute(nativeId, $"/commits?sha={commits[0].Value}&per_page=50", "/commits");
            JsonElement response = (await read(route, false, cancellationToken).ConfigureAwait(false))!.Value;
            foreach (JsonElement entry in HostedGitJson.Array(response))
            {
                string hash = HostedGitJson.ObjectId(entry, "sha");
                if (wanted.Contains(hash))
                {
                    activity.RecordCommit(hash);
                }
            }
        }
        catch (WorkspaceProviderException failure)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (failure.Failure != WorkspaceProviderFailure.NotFound)
            {
                activity.MarkIncomplete();
            }
        }
    }

    private static bool IsMergedInto(JsonElement pull, string branch, long nativeId)
    {
        if (HostedGitJson.Member(pull, "merged_at").ValueKind != JsonValueKind.String)
        {
            return false;
        }

        JsonElement target = HostedGitJson.Member(pull, "base");
        return HostedGitJson.Text(target, "ref") == branch
            && HostedGitJson.Member(HostedGitJson.Member(target, "repo"), "id") is { ValueKind: JsonValueKind.Number } id
            && id.TryGetInt64(out long repositoryId) && repositoryId == nativeId;
    }

    /// <inheritdoc />
    public async Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string reference,
        CancellationToken cancellationToken)
    {
        string path = string.Join('/', reference["refs/".Length..].Split('/').Select(Uri.EscapeDataString));
        JsonElement response = await http.JsonAsync(connection, RepositoryRoute(repository.Identity.NativeRepositoryId, $"/git/ref/{path}", "/git/ref/{ref}"),
            cancellationToken).ConfigureAwait(false);
        if (HostedGitJson.Text(response, "ref") != reference)
        {
            throw WorkspaceProviderException.Unavailable("GitHub returned a different reference.");
        }

        return HostedGitJson.ObjectId(HostedGitJson.Member(response, "object"), "sha");
    }

    /// <summary>
    /// Reads captured file bytes and last-change identity from a verified commit in the selected repository.
    /// </summary>
    /// <inheritdoc />
    /// <exception cref="WorkspaceProviderException">The requested path or provider evidence is unavailable or invalid.</exception>
    public async Task<GitFileAtCommit> ReadFileAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        string path, int sizeLimit, GitObjectMemo objects, CancellationToken cancellationToken)
    {
        string id = repository.Identity.NativeRepositoryId;
        // A commit and a tree are named by their content, so one read serves every file of the inspection.
        JsonElement pinned = await objects.GetAsync($"commit:{commit}", () =>
            http.JsonAsync(connection, CommitRoute(id, commit), cancellationToken)).ConfigureAwait(false);
        HostedGitJson.RequireCommit(pinned, "sha", commit, "GitHub");

        string tree = HostedGitJson.ObjectId(HostedGitJson.Member(pinned, "tree"), "sha");
        string[] segments = path.Split('/');
        for (int index = 0; index < segments.Length; index++)
        {
            string listed = tree;
            JsonElement listing = await objects.GetAsync($"tree:{listed}", () =>
                http.JsonAsync(connection, RepositoryRoute(id, $"/git/trees/{listed}", "/git/trees/{sha}"), cancellationToken)).ConfigureAwait(false);
            if (HostedGitJson.Flag(listing, "truncated"))
            {
                throw WorkspaceProviderException.Unavailable("GitHub returned an incomplete tree for the selected path.");
            }

            JsonElement entry = HostedGitJson.Array(listing, "tree")
                .FirstOrDefault(item => HostedGitJson.Text(item, "path") == segments[index]);
            bool last = index == segments.Length - 1;
            if (entry.ValueKind != JsonValueKind.Object || (last
                ? HostedGitJson.Text(entry, "mode") is not ("100644" or "100755")
                : HostedGitJson.Text(entry, "type") != "tree"))
            {
                throw WorkspaceProviderException.Invalid("The selected path must name a regular file at the inspected commit.");
            }

            tree = HostedGitJson.ObjectId(entry, "sha");
        }

        byte[] content = await http.BlobAsync(connection, RepositoryRoute(id, $"/git/blobs/{tree}", "/git/blobs/{sha}"), "application/vnd.github.raw+json",
            sizeLimit, cancellationToken).ConfigureAwait(false);
        string query = $"/commits?sha={commit}&path={Uri.EscapeDataString(path)}&per_page=1";
        JsonElement history = await http.JsonAsync(connection, RepositoryRoute(id, query, "/commits"), cancellationToken).ConfigureAwait(false);
        return new(content, HostedGitJson.ObjectId(HostedGitJson.First(history), "sha"));
    }

    private async Task<ResolvedHostedRepository> ReadRepositoryAsync(WorkspaceProviderConnection connection, HostedProviderRoute route, CancellationToken cancellationToken)
    {
        JsonElement payload = await http.JsonAsync(connection, route, cancellationToken).ConfigureAwait(false);
        return ReadRepository(connection, payload);
    }

    private async Task<JsonElement> ReadRepositoryPageAsync(WorkspaceProviderConnection connection, HostedProviderRoute route,
        CancellationToken cancellationToken)
    {
        try
        {
            return await http.JsonAsync(connection, route, cancellationToken).ConfigureAwait(false);
        }
        catch (WorkspaceProviderException error) when (error.Failure == WorkspaceProviderFailure.NotFound)
        {
            throw WorkspaceProviderException.Unavailable("GitHub repository listing requires an approved workspace credential. You can paste a public repository URL.", error);
        }
    }

    private static ResolvedHostedRepository ReadRepository(WorkspaceProviderConnection connection, JsonElement payload)
    {
        string owner = HostedGitJson.Text(HostedGitJson.Member(payload, "owner"), "login");
        string name = HostedGitJson.Text(payload, "name");
        JsonElement nativeId = HostedGitJson.Member(payload, "id");
        if (!GitHubRepositoryAddress.TryParse($"https://github.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}", out _) ||
            nativeId.ValueKind != JsonValueKind.Number || !nativeId.TryGetInt64(out long id) || id <= 0)
        {
            throw WorkspaceProviderException.InvalidMetadata("GitHub returned an invalid repository identity.");
        }

        string locator = $"{owner}/{name}";
        return new(new("github", $"https://github.com/{owner.ToLowerInvariant()}", id.ToString(CultureInfo.InvariantCulture)), locator, name,
            new Uri(connection.ServiceUrl, locator + ".git"));
    }

    private static HostedProviderRoute CommitRoute(string id, string commit) => RepositoryRoute(id, $"/git/commits/{commit}", "/git/commits/{sha}");

    private static HostedProviderRoute RepositoryRoute(string id, string relative = "", string template = "") =>
        long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out long numeric) && numeric > 0
            ? Route($"repositories/{numeric.ToString(CultureInfo.InvariantCulture)}{relative}", "/repositories/{id}" + template)
            : throw WorkspaceProviderException.Unavailable("The retained GitHub repository identity is invalid.");

    private static HostedProviderRoute Route(string path, string template) => new(new Uri("https://api.github.com/" + path), template);
}
