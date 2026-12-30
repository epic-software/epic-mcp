using System.Text.Json;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Reads Azure DevOps objects using the admitted organization and native repository ID.
/// </summary>
internal sealed class AdoHostedGitProvider(HostedProviderHttp http) : IHostedGitProvider
{
    /// <summary>
    /// Caps the answer of a listing, in bytes. Azure DevOps sends every repository of the organization in
    /// one answer, and an organization with thousands of them exceeds the 4 MiB of other metadata.
    /// </summary>
    private const int ListingLimit = 16 * 1024 * 1024;

    private const int RepositoryPageSize = 100;
    private const int MaximumRefPages = 8;

    /// <summary>
    /// Lists visible repositories across the projects of the approved Azure DevOps organization, without the
    /// disabled ones, which cannot be used. They keep the order of the provider.
    /// </summary>
    public Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken) =>
        ReadListAsync(connection, cancellationToken);

    /// <summary>
    /// Cuts one page from the list, which Azure DevOps answers in one piece, in the order of the native IDs. The
    /// next page starts after the last ID of this one, so a repository that is deleted in between moves no other.
    /// </summary>
    /// <inheritdoc />
    public async Task<HostedRepositoryPage> ListPageAsync(WorkspaceProviderConnection connection, string? cursor, CancellationToken cancellationToken)
    {
        string? after = cursor is null ? null : HostedRepositoryCursor.ReadAfter(cursor);
        ResolvedHostedRepository[] listed = await ReadListAsync(connection, cancellationToken).ConfigureAwait(false);

        // Without a cursor every ID counts as later. One more than a page holds tells whether there is a next one.
        ResolvedHostedRepository[] remaining = listed
            .Where(repository => string.CompareOrdinal(repository.Identity.NativeRepositoryId, after) > 0)
            .OrderBy(repository => repository.Identity.NativeRepositoryId, StringComparer.Ordinal)
            .Take(RepositoryPageSize + 1).ToArray();
        return remaining.Length <= RepositoryPageSize
            ? new(remaining, NextCursor: null)
            : new(remaining[..RepositoryPageSize], HostedRepositoryCursor.After(remaining[RepositoryPageSize - 1].Identity.NativeRepositoryId));
    }

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> FindAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken)
    {
        if (locator.Split('/') is not [string project, string repository] || !AzureDevOpsOrigin.IsValidProject(project)
            || !ValidSegment(repository))
        {
            throw WorkspaceProviderException.Invalid("Use project/repository for Azure DevOps.");
        }

        HostedProviderRoute route = Build(connection, $"{Uri.EscapeDataString(project)}/_apis/git/repositories/{Uri.EscapeDataString(repository)}",
            "/{project}/_apis/git/repositories/{repository}");
        return ReadRepositoryAsync(HostedReadAccess.Discover(connection), route, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> FindByIdAsync(WorkspaceProviderConnection connection, string repositoryId, CancellationToken cancellationToken) =>
        ReadRepositoryAsync(HostedReadAccess.Discover(connection, repositoryId), RepositoryRoute(connection, repositoryId), cancellationToken);

    /// <inheritdoc />
    public async Task VerifyReadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, CancellationToken cancellationToken)
    {
        string id = repository.Identity.NativeRepositoryId;
        JsonElement result = await http.JsonAsync(HostedReadAccess.Code(connection, id), RepositoryRoute(connection, id, "/refs", "$top=1", "/refs"),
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
        JsonElement? response = await http.CommitJsonAsync(HostedReadAccess.Code(connection, nativeRepositoryId), route, cancellationToken)
            .ConfigureAwait(false);
        if (response is not { } result)
        {
            return null;
        }

        HostedGitJson.RequireCommit(result, "commitId", commit, "Azure DevOps");
        return new HostedCommitMatch(HostedGitJson.ReadCommitUrl(result, "remoteUrl"));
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
                seen.Count > 0, "Azure DevOps did not complete the search for the selected branch.", cancellationToken).ConfigureAwait(false);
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

    /// <summary>
    /// Lists the branches of the repository by its native ID, following the continuation of Azure DevOps.
    /// </summary>
    /// <inheritdoc />
    /// <exception cref="WorkspaceProviderException">
    /// Azure DevOps did not complete the list, or the repository has more branches than the reader follows.
    /// </exception>
    public async Task<HostedBranch[]> ListBranchesAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository,
        CancellationToken cancellationToken)
    {
        const string Incomplete = "Azure DevOps did not complete the branch list.";
        const string Filter = "filter=heads%2F&$top=1000";
        string id = repository.Identity.NativeRepositoryId;
        var branches = new Dictionary<string, HostedBranch>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string query = Filter;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (JsonElement result, string[] continuations) = await ReadRefPageAsync(connection, id, query,
                seen.Count > 0, Incomplete, cancellationToken).ConfigureAwait(false);
            foreach (JsonElement item in HostedGitJson.Array(result, "value"))
            {
                // The filter matches a prefix, so only a name below refs/heads/ is a branch.
                string name = HostedGitJson.Text(item, "name");
                if (name.StartsWith(GitBranchName.Prefix, StringComparison.Ordinal))
                {
                    branches.TryAdd(name, new(name, HostedGitJson.ObjectId(item, "objectId")));
                }
            }

            if (continuations is [] or [""])
            {
                return branches.Values.ToArray();
            }

            if (seen.Count == MaximumRefPages - 1 || continuations is not [string token] || string.IsNullOrWhiteSpace(token) || !seen.Add(token))
            {
                throw WorkspaceProviderException.Unavailable(Incomplete);
            }

            query = Filter + $"&continuationToken={Uri.EscapeDataString(token)}";
        }
    }

    /// <summary>
    /// Reads the entries below one folder in a single request, at the pinned commit.
    /// </summary>
    /// <inheritdoc />
    /// <exception cref="WorkspaceProviderException">The path names no folder, or the provider evidence is unavailable or invalid.</exception>
    public async Task<HostedTree> ReadTreeAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        HostedTreeRequest request, CancellationToken cancellationToken)
    {
        string id = repository.Identity.NativeRepositoryId;
        string scope = "/" + request.Path;
        string query = $"scopePath={Uri.EscapeDataString(scope)}&recursionLevel={(request.Recursive ? "full" : "oneLevel")}"
            + $"&versionDescriptor.version={commit}&versionDescriptor.versionType=commit";
        JsonElement payload = await http.JsonAsync(HostedReadAccess.Code(connection, id),
            RepositoryRoute(connection, id, "/items", query, "/items"), request.SizeLimit, cancellationToken).ConfigureAwait(false);

        // Azure DevOps answers with the folder itself and then with what is below it.
        string below = scope.Length == 1 ? scope : scope + "/";
        var entries = new List<HostedTreeEntry>();
        bool folderSeen = false;
        foreach (JsonElement item in HostedGitJson.Array(payload, "value"))
        {
            string path = HostedGitJson.Text(item, "path");
            string type = HostedGitJson.Text(item, "gitObjectType");
            if (path == scope)
            {
                if (type != "tree")
                {
                    throw WorkspaceProviderException.Invalid("The selected path must name a folder at the inspected commit.");
                }

                folderSeen = true;
                continue;
            }

            // Azure DevOps finds a path whatever its case and answers with the spelling the commit holds.
            // Git counts paths that differ in case as different paths, so the answer is about another path
            // than the one that was asked for.
            if (!folderSeen && string.Equals(path, scope, StringComparison.OrdinalIgnoreCase))
            {
                throw WorkspaceProviderException.Invalid("The selected path must name a folder at the inspected commit.");
            }

            if (!path.StartsWith(below, StringComparison.Ordinal) || path.Length == below.Length)
            {
                throw WorkspaceProviderException.InvalidMetadata("Azure DevOps returned an entry outside the selected folder.");
            }

            HostedTreeEntryKind kind = type switch
            {
                "tree" => HostedTreeEntryKind.Folder,
                "commit" => HostedTreeEntryKind.Submodule,
                "blob" => HostedGitJson.Flag(item, "isSymLink") ? HostedTreeEntryKind.SymbolicLink : HostedTreeEntryKind.File,
                _ => throw WorkspaceProviderException.InvalidMetadata("Azure DevOps returned an unknown kind of tree entry.")
            };
            entries.Add(new(path[1..], kind, HostedGitJson.ObjectId(item, "objectId"), Size: null));
        }

        return folderSeen ? new(entries.ToArray(), IsComplete: true)
            : throw WorkspaceProviderException.InvalidMetadata("Azure DevOps did not return the selected folder.");
    }

    /// <summary>
    /// Refuses the read: this reader has no runs read for Azure DevOps.
    /// </summary>
    /// <inheritdoc />
    public Task<HostedRunPage> ListRunsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, int page,
        CancellationToken cancellationToken) => throw RunsUnsupported();

    /// <summary>
    /// Refuses the read: this reader has no runs read for Azure DevOps.
    /// </summary>
    /// <inheritdoc />
    public Task<HostedRunDetail> ReadRunAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, long runId,
        CancellationToken cancellationToken) => throw RunsUnsupported();

    private static WorkspaceProviderException RunsUnsupported() =>
        WorkspaceProviderException.Invalid("Reading automated runs is not supported for Azure DevOps.");

    // A later page that Azure DevOps hides leaves the read unfinished, which says nothing about the branches.
    // A credential source that issues nothing for that page has reported why in its own words.
    private Task<(JsonElement Value, string[] Continuations)> ReadRefPageAsync(WorkspaceProviderConnection connection,
        string id, string query, bool isContinuation, string incomplete, CancellationToken cancellationToken) =>
        http.JsonPageAsync(HostedReadAccess.Code(connection, id), RepositoryRoute(connection, id, "/refs", query, "/refs"),
            isContinuation ? _ => WorkspaceProviderException.Unavailable(incomplete) : null,
            cancellationToken);

    /// <inheritdoc />
    public async Task<GitFileAtCommit> ReadFileAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        string path, int sizeLimit, GitObjectMemo objects, CancellationToken cancellationToken)
    {
        // Azure DevOps resolves a path in one request, so there is no shared object to remember.
        string id = repository.Identity.NativeRepositoryId;
        ProviderCredentialRequest code = HostedReadAccess.Code(connection, id);
        string encoded = Uri.EscapeDataString("/" + path);
        string version = $"versionDescriptor.version={commit}&versionDescriptor.versionType=commit";
        JsonElement item = await http.JsonAsync(code, RepositoryRoute(connection, id, "/items", $"path={encoded}&{version}", "/items"),
            cancellationToken).ConfigureAwait(false);
        if (HostedGitJson.Text(item, "path") != "/" + path || HostedGitJson.Text(item, "gitObjectType") != "blob"
            || HostedGitJson.Flag(item, "isSymLink"))
        {
            throw WorkspaceProviderException.Invalid("The selected path must name a regular file at the inspected commit.");
        }

        string blob = HostedGitJson.ObjectId(item, "objectId");
        byte[] content = await http.BlobAsync(code, RepositoryRoute(connection, id, $"/blobs/{blob}", "resolveLfs=false", "/blobs/{sha}"),
            "application/octet-stream", sizeLimit, cancellationToken).ConfigureAwait(false);
        string query = $"searchCriteria.itemPath={encoded}&searchCriteria.itemVersion.version={commit}&searchCriteria.itemVersion.versionType=commit"
            + "&searchCriteria.historyMode=simplifiedHistory&$top=1";
        JsonElement history = await http.JsonAsync(code, RepositoryRoute(connection, id, "/commits", query, "/commits"), cancellationToken).ConfigureAwait(false);
        return new(content, HostedGitJson.ObjectId(HostedGitJson.First(HostedGitJson.Member(history, "value")), "commitId"));
    }

    private async Task<ResolvedHostedRepository> ReadRepositoryAsync(ProviderCredentialRequest request, HostedProviderRoute route, CancellationToken cancellationToken)
    {
        JsonElement payload = await http.JsonAsync(request, route, cancellationToken).ConfigureAwait(false);
        return ReadRepository(request.Connection, payload);
    }

    /// <summary>
    /// Reads the repositories of the organization that can be used, in the order of the provider. One that is
    /// answered twice is kept once, as it was answered first.
    /// </summary>
    private async Task<ResolvedHostedRepository[]> ReadListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken)
    {
        HostedProviderRoute route = Build(connection, "_apis/git/repositories", "/_apis/git/repositories", "includeHidden=false");
        JsonElement payload = await http.JsonAsync(HostedReadAccess.Discover(connection), route, ListingLimit, cancellationToken)
            .ConfigureAwait(false);
        return HostedGitJson.Array(payload, "value").Select(entry => ReadRepository(connection, entry))
            .DistinctBy(repository => repository.Identity.NativeRepositoryId, StringComparer.Ordinal)
            .Where(repository => !repository.IsDisabled).ToArray();
    }

    private static ResolvedHostedRepository ReadRepository(WorkspaceProviderConnection connection, JsonElement payload)
    {
        JsonElement container = HostedGitJson.Member(payload, "project");
        string project = HostedGitJson.Text(container, "name");
        string name = HostedGitJson.Text(payload, "name");
        if (HostedGitJson.GuidId(HostedGitJson.Text(payload, "id")) is not { } id || !ValidSegment(project) || !ValidSegment(name))
        {
            throw WorkspaceProviderException.InvalidMetadata("Azure DevOps returned an invalid repository identity.");
        }

        return new(new("ado", connection.ServiceUrl.AbsoluteUri.TrimEnd('/'), id), $"{project}/{name}", name,
            new Uri(connection.ServiceUrl, $"{Uri.EscapeDataString(project)}/_git/{Uri.EscapeDataString(name)}"))
        {
            // Azure DevOps names the default branch in full. It is passed on only as a name Git can hold.
            DefaultBranch = HostedGitJson.OptionalText(payload, "defaultBranch") is { } branch && GitBranchName.IsValid(branch) ? branch : null,
            OwnerId = HostedGitJson.GuidId(HostedGitJson.OptionalText(container, "id")),
            Visibility = HostedGitJson.Visibility(container, "visibility"),
            IsDisabled = HostedGitJson.Flag(payload, "isDisabled")
        };
    }

    /// <summary>
    /// Builds a route below one repository by its stable ID, with the template that names it in a log. An ID in any
    /// other form than this reader returns it, such as one in upper case or with white space around it, would ask for a
    /// credential for another text than the repository that is read, so it is refused.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">
    /// The ID is not a GUID in lowercase with hyphens, or it is the empty one. It fails as
    /// <see cref="WorkspaceProviderFailure.Unavailable"/>.
    /// </exception>
    private static HostedProviderRoute RepositoryRoute(WorkspaceProviderConnection connection, string id, string suffix = "",
        string query = "", string template = "") =>
        HostedGitJson.GuidId(id) is { } native && native == id
            ? Build(connection, $"_apis/git/repositories/{id}{suffix}", "/_apis/git/repositories/{id}" + template, query)
            : throw WorkspaceProviderException.Unavailable("The retained Azure DevOps repository identity is invalid.");

    private static HostedProviderRoute Build(WorkspaceProviderConnection connection, string path, string template, string query = "") =>
        new(new Uri(connection.ServiceUrl, $"{path}?api-version=7.1&{query}"), "/{organization}" + template);

    /// <summary>
    /// Admits a decoded project or repository name as one route segment.
    /// </summary>
    internal static bool ValidSegment(string value) => AzureDevOpsOrigin.IsValidSegment(value);
}
