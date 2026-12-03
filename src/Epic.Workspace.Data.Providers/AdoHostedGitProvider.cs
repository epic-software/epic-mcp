using System.Text.Json;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Reads Azure DevOps objects using the admitted organization and native repository ID.
/// </summary>
internal sealed class AdoHostedGitProvider(HostedProviderHttp http) : IHostedGitProvider
{
    private const int MaximumRefPages = 8;

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> FindAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken)
    {
        if (locator.Split('/') is not [string project, string repository] || !ValidSegment(project) || !ValidSegment(repository))
        {
            throw WorkspaceProviderException.Invalid("Use project/repository for Azure DevOps.");
        }

        Uri route = Build(connection, $"{Uri.EscapeDataString(project)}/_apis/git/repositories/{Uri.EscapeDataString(repository)}");
        return ReadRepositoryAsync(connection, route, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> FindByIdAsync(WorkspaceProviderConnection connection, string repositoryId, CancellationToken cancellationToken) =>
        ReadRepositoryAsync(connection, RepositoryRoute(connection, repositoryId), cancellationToken);

    /// <inheritdoc />
    public async Task VerifyReadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, CancellationToken cancellationToken)
    {
        JsonElement result = await http.JsonAsync(connection, RepositoryRoute(connection, repository.Identity.NativeRepositoryId, "/refs", "$top=1"),
            cancellationToken).ConfigureAwait(false);
        _ = HostedGitJson.Array(result, "value");
    }

    /// <summary>
    /// Requires a complete Azure DevOps response that confirms the exact commit under the repository ID.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">The provider could not confirm the requested commit.</exception>
    public async Task VerifyCommitAsync(WorkspaceProviderConnection connection, string repositoryId, string commit,
        CancellationToken cancellationToken)
    {
        JsonElement result = await http.JsonAsync(connection, RepositoryRoute(connection, repositoryId, $"/commits/{commit}"),
            cancellationToken, requireCompleteResponse: true).ConfigureAwait(false);
        HostedGitJson.RequireCommit(result, "commitId", commit, "Azure DevOps");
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
            return await http.JsonPageAsync(connection, RepositoryRoute(connection, id, "/refs", query), cancellationToken)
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
        JsonElement item = await http.JsonAsync(connection, RepositoryRoute(connection, id, "/items", $"path={encoded}&{version}"),
            cancellationToken).ConfigureAwait(false);
        if (HostedGitJson.Text(item, "path") != "/" + path || HostedGitJson.Text(item, "gitObjectType") != "blob"
            || HostedGitJson.Flag(item, "isSymLink"))
        {
            throw WorkspaceProviderException.Invalid("The selected path must name a regular file at the inspected commit.");
        }

        string blob = HostedGitJson.ObjectId(item, "objectId");
        byte[] content = await http.BlobAsync(connection, RepositoryRoute(connection, id, $"/blobs/{blob}", "resolveLfs=false"),
            "application/octet-stream", sizeLimit, cancellationToken).ConfigureAwait(false);
        string query = $"searchCriteria.itemPath={encoded}&searchCriteria.itemVersion.version={commit}&searchCriteria.itemVersion.versionType=commit"
            + "&searchCriteria.historyMode=simplifiedHistory&$top=1";
        JsonElement history = await http.JsonAsync(connection, RepositoryRoute(connection, id, "/commits", query), cancellationToken).ConfigureAwait(false);
        return new(content, HostedGitJson.ObjectId(HostedGitJson.First(HostedGitJson.Member(history, "value")), "commitId"));
    }

    private async Task<ResolvedHostedRepository> ReadRepositoryAsync(WorkspaceProviderConnection connection, Uri route, CancellationToken cancellationToken)
    {
        JsonElement payload = await http.JsonAsync(connection, route, cancellationToken).ConfigureAwait(false);
        string project = HostedGitJson.Text(HostedGitJson.Member(payload, "project"), "name");
        string name = HostedGitJson.Text(payload, "name");
        if (!Guid.TryParse(HostedGitJson.Text(payload, "id"), out Guid id) || id == Guid.Empty || !ValidSegment(project) || !ValidSegment(name))
        {
            throw WorkspaceProviderException.InvalidMetadata("Azure DevOps returned an invalid repository identity.");
        }

        return new(new("ado", connection.ServiceUrl.AbsoluteUri.TrimEnd('/'), id.ToString("D")), $"{project}/{name}", name,
            new Uri(connection.ServiceUrl, $"{Uri.EscapeDataString(project)}/_git/{Uri.EscapeDataString(name)}"));
    }

    private static Uri RepositoryRoute(WorkspaceProviderConnection connection, string id, string suffix = "", string query = "") =>
        Guid.TryParseExact(id, "D", out Guid native) && native != Guid.Empty
            ? Build(connection, $"_apis/git/repositories/{native:D}{suffix}", query)
            : throw WorkspaceProviderException.Unavailable("The retained Azure DevOps repository identity is invalid.");

    private static Uri Build(WorkspaceProviderConnection connection, string path, string query = "") =>
        new(connection.ServiceUrl, $"{path}?api-version=7.1&{query}");

    private static bool ValidSegment(string value) => !string.IsNullOrWhiteSpace(value) && value is not ("." or "..")
        && !value.Any(character => char.IsControl(character) || character is '/' or '\\');
}
