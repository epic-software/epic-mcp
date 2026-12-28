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

    /// <summary>
    /// Lists the repositories that the credential of the workspace connection can discover.
    /// </summary>
    /// <remarks>
    /// A configured token lists what its person can see. A token of an installation has no person, so it
    /// lists the repositories of that installation, which GitHub answers on a route of its own. That route
    /// announces the number of repositories, and a list that ends with fewer of them is not returned.
    /// </remarks>
    /// <exception cref="WorkspaceProviderException">
    /// GitHub did not complete the list, or the connection may not list repositories.
    /// </exception>
    public async Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken)
    {
        ProviderCredentialRequest request = HostedReadAccess.Discover(connection);
        var repositories = new Dictionary<string, ResolvedHostedRepository>(StringComparer.Ordinal);
        bool? ofInstallation = null;
        for (int page = 1; page <= MaximumRepositoryPages; page++)
        {
            int number = page;

            // Build each page locally so a continuation cannot choose a different endpoint for the credential.
            JsonElement payload = await ReadRepositoryPageAsync(request, kind =>
            {
                // The two routes list different repositories, so one list never joins pages of both.
                bool installation = kind == ProviderCredentialKind.Installation;
                return (ofInstallation ??= installation) == installation ? ListRoute(installation, number) : throw Incomplete();
            }, cancellationToken).ConfigureAwait(false);
            JsonElement listed = ofInstallation == true ? HostedGitJson.Member(payload, "repositories") : payload;
            JsonElement.ArrayEnumerator entries = HostedGitJson.Array(listed);
            int previousCount = repositories.Count;
            foreach (JsonElement entry in entries)
            {
                ResolvedHostedRepository repository = ReadRepository(connection, entry);
                repositories.TryAdd(repository.Identity.NativeRepositoryId, repository);
            }

            if (listed.GetArrayLength() < RepositoryPageSize)
            {
                // A short page ends the list. Only the route of an installation announces how many
                // repositories there are, and a list that ends below that count is not the whole list.
                return ofInstallation == true && repositories.Count < AnnouncedCount(payload)
                    ? throw Incomplete()
                    : repositories.Values.ToArray();
            }

            if (repositories.Count == previousCount)
            {
                break;
            }
        }

        throw Incomplete();
    }

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> FindAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken)
    {
        if (locator.Split('/') is not [string owner, string repository] ||
            !GitHubRepositoryAddress.TryParse($"https://github.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository)}", out GitHubRepositoryAddress? parsed))
        {
            throw WorkspaceProviderException.Invalid("Use owner/repository for GitHub.");
        }

        GitHubRoute route = GitHubRoutes.RepositoryRoot(parsed);
        return ReadRepositoryAsync(HostedReadAccess.Discover(connection), new(new Uri(GitHubRoutes.Absolute(route)), route.Template), cancellationToken);
    }

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> FindByIdAsync(WorkspaceProviderConnection connection, string repositoryId, CancellationToken cancellationToken) =>
        ReadRepositoryAsync(HostedReadAccess.Discover(connection, repositoryId), RepositoryRoute(repositoryId), cancellationToken);

    /// <inheritdoc />
    public async Task VerifyReadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, CancellationToken cancellationToken)
    {
        string id = repository.Identity.NativeRepositoryId;
        JsonElement result = await http.JsonAsync(HostedReadAccess.Code(connection, id), RepositoryRoute(id, "/branches?per_page=1", "/branches"),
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
        JsonElement? response = await http.CommitJsonAsync(HostedReadAccess.Code(connection, nativeRepositoryId), CommitRoute(nativeRepositoryId, commit), cancellationToken)
            .ConfigureAwait(false);
        if (response is not { } result)
        {
            return null;
        }

        HostedGitJson.RequireCommit(result, "sha", commit, "GitHub");
        return new HostedCommitMatch(HostedGitJson.ReadCommitUrl(result, "html_url"));
    }

    /// <inheritdoc />
    public async Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string reference,
        CancellationToken cancellationToken)
    {
        string id = repository.Identity.NativeRepositoryId;
        string path = string.Join('/', reference["refs/".Length..].Split('/').Select(Uri.EscapeDataString));
        JsonElement response = await http.JsonAsync(HostedReadAccess.Code(connection, id), RepositoryRoute(id, $"/git/ref/{path}", "/git/ref/{ref}"),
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
        ProviderCredentialRequest code = HostedReadAccess.Code(connection, id);

        // A commit and a tree are named by their content, so one read serves every file of the inspection.
        JsonElement pinned = await objects.GetAsync($"commit:{commit}", () =>
            http.JsonAsync(code, CommitRoute(id, commit), cancellationToken)).ConfigureAwait(false);
        HostedGitJson.RequireCommit(pinned, "sha", commit, "GitHub");

        string tree = HostedGitJson.ObjectId(HostedGitJson.Member(pinned, "tree"), "sha");
        string[] segments = path.Split('/');
        for (int index = 0; index < segments.Length; index++)
        {
            string listed = tree;
            JsonElement listing = await objects.GetAsync($"tree:{listed}", () =>
                http.JsonAsync(code, RepositoryRoute(id, $"/git/trees/{listed}", "/git/trees/{sha}"), cancellationToken)).ConfigureAwait(false);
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

        byte[] content = await http.BlobAsync(code, RepositoryRoute(id, $"/git/blobs/{tree}", "/git/blobs/{sha}"), "application/vnd.github.raw+json",
            sizeLimit, cancellationToken).ConfigureAwait(false);
        string query = $"/commits?sha={commit}&path={Uri.EscapeDataString(path)}&per_page=1";
        JsonElement history = await http.JsonAsync(code, RepositoryRoute(id, query, "/commits"), cancellationToken).ConfigureAwait(false);
        return new(content, HostedGitJson.ObjectId(HostedGitJson.First(history), "sha"));
    }

    private async Task<ResolvedHostedRepository> ReadRepositoryAsync(ProviderCredentialRequest request, HostedProviderRoute route, CancellationToken cancellationToken)
    {
        JsonElement payload = await http.JsonAsync(request, route, cancellationToken).ConfigureAwait(false);
        return ReadRepository(request.Connection, payload);
    }

    private async Task<JsonElement> ReadRepositoryPageAsync(ProviderCredentialRequest request,
        Func<ProviderCredentialKind, HostedProviderRoute> route, CancellationToken cancellationToken)
    {
        try
        {
            return await http.JsonAsync(request, route, cancellationToken).ConfigureAwait(false);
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

    private static HostedProviderRoute ListRoute(bool ofInstallation, int page) => ofInstallation
        ? Route(string.Create(CultureInfo.InvariantCulture, $"installation/repositories?per_page={RepositoryPageSize}&page={page}"), "/installation/repositories")
        : Route(string.Create(CultureInfo.InvariantCulture, $"user/repos?per_page={RepositoryPageSize}&page={page}"), "/user/repos");

    private static int AnnouncedCount(JsonElement payload) =>
        HostedGitJson.Member(payload, "total_count") is { ValueKind: JsonValueKind.Number } total
            && total.TryGetInt32(out int count) && count >= 0
            ? count
            : throw WorkspaceProviderException.InvalidMetadata("GitHub returned an invalid repository count.");

    private static WorkspaceProviderException Incomplete() =>
        WorkspaceProviderException.Unavailable("GitHub did not complete the repository list. Paste a repository URL to link it directly.");

    private static HostedProviderRoute CommitRoute(string id, string commit) => RepositoryRoute(id, $"/git/commits/{commit}", "/git/commits/{sha}");

    private static HostedProviderRoute RepositoryRoute(string id, string relative = "", string template = "") =>
        long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out long numeric) && numeric > 0
            ? Route($"repositories/{numeric.ToString(CultureInfo.InvariantCulture)}{relative}", "/repositories/{id}" + template)
            : throw WorkspaceProviderException.Unavailable("The retained GitHub repository identity is invalid.");

    private static HostedProviderRoute Route(string path, string template) => new(new Uri("https://api.github.com/" + path), template);
}
