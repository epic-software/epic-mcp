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
    private const int BranchPageSize = 100;
    private const int MaximumBranchPages = 100;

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
        var repositories = new Dictionary<string, ResolvedHostedRepository>(StringComparer.Ordinal);
        bool? ofInstallation = null;
        for (int page = 1; page <= MaximumRepositoryPages; page++)
        {
            // Only the first page tells that the connection may not list repositories.
            ListedPage listed = await ReadListPageAsync(connection, ofInstallation, page,
                page == 1 ? ListingHidden : _ => Incomplete(), cancellationToken).ConfigureAwait(false);
            ofInstallation = listed.OfInstallation;
            int previousCount = repositories.Count;
            foreach (ResolvedHostedRepository repository in listed.Repositories)
            {
                repositories.TryAdd(repository.Identity.NativeRepositoryId, repository);
            }

            if (listed.Repositories.Length < RepositoryPageSize)
            {
                // A short page ends the list. Only the route of an installation announces how many
                // repositories there are, and a list that ends below that count is not the whole list.
                return listed.OfInstallation && repositories.Count < AnnouncedCount(listed.Payload)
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

    /// <summary>
    /// Lists one page of the provider. Its cursor holds the route of the list and the number of the next page.
    /// </summary>
    /// <remarks>
    /// Nothing is kept between two calls, so the count of an installation is compared with the entries up to and
    /// including this page, also when a page repeats a repository of an earlier one. A full page that passes the
    /// count, and any page that repeats a repository of its own, leaves the list unfinished. A later page that GitHub
    /// hides leaves the list unfinished. Only the first page tells that the connection may not list repositories.
    /// </remarks>
    /// <inheritdoc />
    /// <exception cref="WorkspaceProviderException">
    /// The cursor is not one of this list, GitHub did not complete the list, or the connection may not list
    /// repositories.
    /// </exception>
    public async Task<HostedRepositoryPage> ListPageAsync(WorkspaceProviderConnection connection, string? cursor, CancellationToken cancellationToken)
    {
        (bool? ofInstallation, int page) = cursor is null ? ((bool?)null, 1) : HostedRepositoryCursor.ReadGitHubPage(cursor, MaximumRepositoryPages);
        ListedPage listed = await ReadListPageAsync(connection, ofInstallation, page,
            page == 1 ? ListingHidden : _ => Incomplete(), cancellationToken).ConfigureAwait(false);
        int entries = listed.Repositories.Length;
        if (entries > RepositoryPageSize)
        {
            throw WorkspaceProviderException.InvalidMetadata("GitHub returned more repositories than a page holds.");
        }

        ResolvedHostedRepository[] repositories = listed.Repositories
            .DistinctBy(repository => repository.Identity.NativeRepositoryId, StringComparer.Ordinal).ToArray();
        bool isFull = entries == RepositoryPageSize;
        bool hasNext = isFull;
        if (listed.OfInstallation)
        {
            // The count decides whether a full page is the last one. A full page that passes the count contradicts
            // it. A page that repeats a repository holds fewer than it counts for. Going on would hide what is missing.
            int announced = AnnouncedCount(listed.Payload);
            int read = (page - 1) * RepositoryPageSize + entries;
            if (repositories.Length < entries || (isFull ? read > announced : read < announced))
            {
                throw Incomplete();
            }

            hasNext = isFull && read < announced;
        }

        if (hasNext && page == MaximumRepositoryPages)
        {
            throw Incomplete();
        }

        return new(repositories, hasNext ? HostedRepositoryCursor.GitHubPage(listed.OfInstallation, page + 1) : null);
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

    /// <summary>
    /// Lists the branches of the repository page by page, by its native ID.
    /// </summary>
    /// <inheritdoc />
    /// <exception cref="WorkspaceProviderException">
    /// GitHub did not complete the list, or the repository has more branches than the reader follows.
    /// </exception>
    public async Task<HostedBranch[]> ListBranchesAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository,
        CancellationToken cancellationToken)
    {
        string id = repository.Identity.NativeRepositoryId;
        ProviderCredentialRequest code = HostedReadAccess.Code(connection, id);
        var branches = new Dictionary<string, HostedBranch>(StringComparer.Ordinal);
        for (int page = 1; page <= MaximumBranchPages; page++)
        {
            HostedProviderRoute route = RepositoryRoute(id,
                string.Create(CultureInfo.InvariantCulture, $"/branches?per_page={BranchPageSize}&page={page}"), "/branches");

            // A later page that GitHub hides leaves the list unfinished, which says nothing about the repository.
            Func<WorkspaceProviderException, WorkspaceProviderException>? whenHidden = page == 1 ? null : _ => IncompleteBranches();
            JsonElement payload = await http.JsonAsync(code, _ => route, whenHidden, cancellationToken).ConfigureAwait(false);
            int previousCount = branches.Count;
            foreach (JsonElement entry in HostedGitJson.Array(payload))
            {
                // A branch that moves to a later page while the list is read is kept as it was first seen.
                string name = GitBranchName.Prefix + HostedGitJson.Text(entry, "name");
                branches.TryAdd(name, new(name, HostedGitJson.ObjectId(HostedGitJson.Member(entry, "commit"), "sha")));
            }

            if (payload.GetArrayLength() < BranchPageSize)
            {
                return branches.Values.ToArray();
            }

            if (branches.Count == previousCount)
            {
                // A full page without a new branch is a list that does not advance.
                break;
            }
        }

        throw IncompleteBranches();
    }

    /// <summary>
    /// Reads the entries below one folder of a verified commit, walking down to the folder one tree at a time.
    /// </summary>
    /// <inheritdoc />
    /// <exception cref="WorkspaceProviderException">The path names no folder, or the provider evidence is unavailable or invalid.</exception>
    public async Task<HostedTree> ReadTreeAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        HostedTreeRequest request, CancellationToken cancellationToken)
    {
        string id = repository.Identity.NativeRepositoryId;
        ProviderCredentialRequest code = HostedReadAccess.Code(connection, id);
        JsonElement pinned = await http.JsonAsync(code, CommitRoute(id, commit), cancellationToken).ConfigureAwait(false);
        HostedGitJson.RequireCommit(pinned, "sha", commit, "GitHub");

        string tree = HostedGitJson.ObjectId(HostedGitJson.Member(pinned, "tree"), "sha");
        // A folder on the way may be larger than other metadata when the caller accepts a larger answer.
        int walkLimit = Math.Max(request.SizeLimit, HostedProviderHttp.ResponseLimit);
        foreach (string segment in request.Path.Length == 0 ? [] : request.Path.Split('/'))
        {
            JsonElement parent = await http.JsonAsync(code, TreeRoute(id, tree, recursive: false), walkLimit, cancellationToken)
                .ConfigureAwait(false);
            if (HostedGitJson.ObjectId(parent, "sha") != tree)
            {
                throw WorkspaceProviderException.Unavailable("GitHub returned a different tree.");
            }

            if (HostedGitJson.Flag(parent, "truncated"))
            {
                throw WorkspaceProviderException.Unavailable("GitHub returned an incomplete tree for the selected path.");
            }

            JsonElement folder = HostedGitJson.Array(parent, "tree").FirstOrDefault(item => HostedGitJson.Text(item, "path") == segment);
            if (folder.ValueKind != JsonValueKind.Object || HostedGitJson.Text(folder, "type") != "tree")
            {
                throw WorkspaceProviderException.Invalid("The selected path must name a folder at the inspected commit.");
            }

            tree = HostedGitJson.ObjectId(folder, "sha");
        }

        JsonElement listing = await http.JsonAsync(code, TreeRoute(id, tree, request.Recursive), request.SizeLimit, cancellationToken)
            .ConfigureAwait(false);
        if (HostedGitJson.ObjectId(listing, "sha") != tree)
        {
            throw WorkspaceProviderException.Unavailable("GitHub returned a different tree.");
        }

        string prefix = request.Path.Length == 0 ? "" : request.Path + "/";
        HostedTreeEntry[] entries = HostedGitJson.Array(listing, "tree").Select(entry => ReadEntry(prefix, entry)).ToArray();
        return new(entries, !HostedGitJson.Flag(listing, "truncated"));
    }

    /// <inheritdoc />
    public Task<HostedRunPage> ListRunsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, int page,
        CancellationToken cancellationToken) => new GitHubRunsReader(http).ListAsync(connection, repository, page, cancellationToken);

    /// <inheritdoc />
    public Task<HostedRunDetail> ReadRunAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, long runId,
        CancellationToken cancellationToken) => new GitHubRunsReader(http).ReadAsync(connection, repository, runId, cancellationToken);

    /// <summary>
    /// Reads one page of the route that belongs to the kind of the credential issued for this read.
    /// </summary>
    /// <param name="connection">The normalized provider connection.</param>
    /// <param name="ofInstallation">The route the list is on, or null when this page starts it.</param>
    /// <param name="page">The number of the page, from 1.</param>
    /// <param name="whenHidden">Replaces the failure of a page that GitHub hides.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    private async Task<ListedPage> ReadListPageAsync(WorkspaceProviderConnection connection, bool? ofInstallation, int page,
        Func<WorkspaceProviderException, WorkspaceProviderException> whenHidden, CancellationToken cancellationToken)
    {
        bool installation = false;

        // Build each page locally so a continuation cannot choose a different endpoint for the credential.
        JsonElement payload = await http.JsonAsync(HostedReadAccess.Discover(connection), kind =>
        {
            // The two routes list different repositories, so one list never joins pages of both.
            installation = kind == ProviderCredentialKind.Installation;
            return (ofInstallation ?? installation) == installation ? ListRoute(installation, page) : throw Incomplete();
        }, whenHidden, cancellationToken).ConfigureAwait(false);
        JsonElement listed = installation ? HostedGitJson.Member(payload, "repositories") : payload;
        return new(HostedGitJson.Array(listed).Select(entry => ReadRepository(connection, entry)).ToArray(), installation, payload);
    }

    private async Task<ResolvedHostedRepository> ReadRepositoryAsync(ProviderCredentialRequest request, HostedProviderRoute route, CancellationToken cancellationToken)
    {
        JsonElement payload = await http.JsonAsync(request, route, cancellationToken).ConfigureAwait(false);
        return ReadRepository(request.Connection, payload);
    }

    // GitHub hides the list from a read without a usable token. Only that answer gets this recovery text: a
    // credential source that issues nothing for the listing has reported why in its own words.
    private static WorkspaceProviderException ListingHidden(WorkspaceProviderException hidden) =>
        WorkspaceProviderException.Unavailable("GitHub repository listing requires an approved workspace credential. You can paste a public repository URL.", hidden);

    private static ResolvedHostedRepository ReadRepository(WorkspaceProviderConnection connection, JsonElement payload)
    {
        JsonElement account = HostedGitJson.Member(payload, "owner");
        string owner = HostedGitJson.Text(account, "login");
        string name = HostedGitJson.Text(payload, "name");
        if (!GitHubRepositoryAddress.TryParse($"https://github.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}", out _) ||
            HostedGitJson.NumericId(HostedGitJson.Member(payload, "id")) is not { } id)
        {
            throw WorkspaceProviderException.InvalidMetadata("GitHub returned an invalid repository identity.");
        }

        string locator = $"{owner}/{name}";
        return new(new("github", $"https://github.com/{owner.ToLowerInvariant()}", id), locator, name,
            new Uri(connection.ServiceUrl, locator + ".git"))
        {
            // A default branch is passed on only as a name Git can hold, like the branches of the list.
            DefaultBranch = HostedGitJson.OptionalText(payload, "default_branch") is { } branch
                && GitBranchName.IsValid(GitBranchName.Prefix + branch) ? GitBranchName.Prefix + branch : null,
            OwnerId = account.TryGetProperty("id", out JsonElement ownerId) ? HostedGitJson.NumericId(ownerId) : null,
            Visibility = ReadVisibility(payload),
            IsDisabled = HostedGitJson.Flag(payload, "disabled")
        };
    }

    /// <summary>
    /// Reads who can see the repository. GitHub states it twice, and an internal repository can carry a false
    /// <c>private</c>, so the repository is public only when neither statement says otherwise.
    /// </summary>
    private static HostedRepositoryVisibility? ReadVisibility(JsonElement payload) =>
        !payload.TryGetProperty("private", out JsonElement hidden) ? null : hidden.ValueKind switch
        {
            JsonValueKind.True => HostedRepositoryVisibility.Private,
            JsonValueKind.False when !payload.TryGetProperty("visibility", out _) => HostedRepositoryVisibility.Public,
            JsonValueKind.False => HostedGitJson.Visibility(payload, "visibility"),
            _ => null
        };

    private static HostedTreeEntry ReadEntry(string prefix, JsonElement entry)
    {
        HostedTreeEntryKind kind = (HostedGitJson.Text(entry, "type"), HostedGitJson.Text(entry, "mode")) switch
        {
            ("tree", _) => HostedTreeEntryKind.Folder,
            ("commit", _) => HostedTreeEntryKind.Submodule,
            ("blob", "120000") => HostedTreeEntryKind.SymbolicLink,
            ("blob", _) => HostedTreeEntryKind.File,
            _ => throw WorkspaceProviderException.InvalidMetadata("GitHub returned an unknown kind of tree entry.")
        };
        long? size = entry.TryGetProperty("size", out JsonElement stated) && stated.ValueKind == JsonValueKind.Number
            && stated.TryGetInt64(out long bytes) && bytes >= 0 ? bytes : null;
        return new(prefix + HostedGitJson.Text(entry, "path"), kind, HostedGitJson.ObjectId(entry, "sha"), size);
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

    private static WorkspaceProviderException IncompleteBranches() =>
        WorkspaceProviderException.Unavailable("GitHub did not complete the branch list.");

    private static HostedProviderRoute CommitRoute(string id, string commit) => RepositoryRoute(id, $"/git/commits/{commit}", "/git/commits/{sha}");

    private static HostedProviderRoute TreeRoute(string id, string tree, bool recursive) =>
        RepositoryRoute(id, $"/git/trees/{tree}{(recursive ? "?recursive=1" : "")}", "/git/trees/{sha}");

    /// <summary>
    /// Builds a route below one repository by its stable ID, with the template that names it in a log. An ID in any
    /// other form than GitHub writes it, such as one with a leading zero, would ask for a credential for another text
    /// than the repository that is read, so it is refused. The failure is not one of the request: a caller passes an ID
    /// it retained, and a wrong one is no mistake of the person who asks.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">
    /// The ID is not the plain decimal text of a positive whole number. It fails as
    /// <see cref="WorkspaceProviderFailure.Unavailable"/>.
    /// </exception>
    internal static HostedProviderRoute RepositoryRoute(string id, string relative = "", string template = "") =>
        long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out long numeric) && numeric > 0
            && numeric.ToString(CultureInfo.InvariantCulture) == id
            ? Route($"repositories/{id}{relative}", "/repositories/{id}" + template)
            : throw WorkspaceProviderException.Unavailable("The retained GitHub repository identity is invalid.");

    private static HostedProviderRoute Route(string path, string template) => new(new Uri("https://api.github.com/" + path), template);

    /// <summary>
    /// Holds what one page of a repository listing answered.
    /// </summary>
    /// <param name="Repositories">One repository for each entry of the page, in the order of GitHub.</param>
    /// <param name="OfInstallation">Whether the page is of the route of an installation, which announces a count.</param>
    /// <param name="Payload">The answer the count is read from.</param>
    private readonly record struct ListedPage(ResolvedHostedRepository[] Repositories, bool OfInstallation, JsonElement Payload);
}
