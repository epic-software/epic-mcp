using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Domain.Labs;
using Microsoft.Data.Sqlite;

namespace Epic.Labs.Findings.Persistence;

/// <summary>
/// Validates a legacy export before it can modify the shared Epic database.
/// </summary>
public sealed class LegacyWorkspaceImport
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly List<Workspace> _workspaces = [];
    private readonly Dictionary<Guid, (GitRepository Repository, string? LegacyKey, string? CheckoutPath)> _repositories = [];
    private readonly Dictionary<(RemoteProvider Provider, string Url), ProviderConnection> _connections = [];

    private LegacyWorkspaceImport() { }

    /// <summary>
    /// Reports the number of workspace records in the validated import.
    /// </summary>
    public int WorkspaceCount => _workspaces.Count;

    /// <summary>
    /// Reports the number of repository records in the validated import.
    /// </summary>
    public int RepositoryCount => _repositories.Count;

    /// <summary>
    /// Reports the number of clone and hosted links in the validated import.
    /// </summary>
    public int RemoteCount => _repositories.Values.Sum(item => item.Repository.Remotes.Count);

    /// <summary>
    /// Resolves legacy references without opening or writing a database.
    /// </summary>
    public static async Task<LegacyWorkspaceImport> ReadAsync(string sourcePath, Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("An Epic organization ID is required.", nameof(organizationId));

        await using var source = File.OpenRead(sourcePath);
        var document = await JsonSerializer.DeserializeAsync<Export>(source, Json, cancellationToken);
        if (document is not { SchemaVersion: 3 or 4, Workspaces: not null })
            throw new InvalidDataException("Expected a version 3 or 4 workspace export.");

        var catalog = (document.Repositories ?? []).ToDictionary(repository => repository.Key, StringComparer.Ordinal);
        var import = new LegacyWorkspaceImport();
        var workspaceIds = new HashSet<Guid>();
        var workspaceCodes = new HashSet<string>(StringComparer.Ordinal);
        var repositoryKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in document.Workspaces)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var workspace = new Workspace(entry.Id, organizationId, entry.Key, entry.Name);
            if (!workspaceIds.Add(entry.Id) || !workspaceCodes.Add(entry.Key))
                throw new InvalidDataException("The export has a duplicate workspace ID or key.");

            var links = (entry.Links ?? []).ToLookup(link => link.RepositoryKey, StringComparer.Ordinal);
            var matchedKeys = new HashSet<string>(StringComparer.Ordinal);

            foreach (var member in entry.Repositories ?? [])
            {
                var key = member.CacheRepositoryKey;
                if (key is not null && (!repositoryKeys.Add(key) || string.IsNullOrWhiteSpace(key)))
                    throw new InvalidDataException("The export has a duplicate or blank repository cache key.");

                var memberLinks = key is null ? [] : links[key].ToArray();
                var details = key is null ? null : catalog.GetValueOrDefault(key);
                var repository = new GitRepository(member.Id, organizationId, ResolveOrigin(details, memberLinks), member.ShortName);
                workspace.AssignRepository(repository, member.Name);
                var checkoutPath = member.CheckoutPath ?? details?.CheckoutPath;
                if (checkoutPath is not null && !Path.IsPathFullyQualified(checkoutPath))
                    throw new InvalidDataException("A checkout path must be absolute.");
                if (!import._repositories.TryAdd(repository.Id, (repository, key, checkoutPath)))
                    throw new InvalidDataException("The same repository ID appears more than once.");

                if (key is not null)
                    matchedKeys.Add(key);

                import.AddRemotes(repository, details, memberLinks);
            }

            if (links.Any(group => !matchedKeys.Contains(group.Key)))
                throw new InvalidDataException("A remote link has no matching repository in its workspace.");

            import._workspaces.Add(workspace);
        }

        if (catalog.Keys.Any(key => !repositoryKeys.Contains(key)))
            throw new InvalidDataException("The export contains catalog repositories with no workspace member ID.");

        return import;
    }

    /// <summary>
    /// Commits all workspaces together and refuses to replace conflicting stored data.
    /// </summary>
    public async Task ApplyAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        databasePath = FindingsDatabase.ResolvePath(databasePath);
        await FindingsDatabaseMigrator.ApplyAsync(databasePath, cancellationToken: cancellationToken);
        await using var connection = new SqliteConnection(FindingsDatabase.ConnectionString(databasePath));
        await connection.OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();

        foreach (var workspace in _workspaces)
        {
            await InsertAsync(transaction, "epic_workspaces", cancellationToken,
                ("id", workspace.Id), ("organization_id", workspace.OrganizationId),
                ("code", workspace.Code), ("name", workspace.Name));
        }

        foreach (var provider in _connections.Values)
        {
            await InsertAsync(transaction, "epic_provider_connections", cancellationToken,
                ("id", provider.Id), ("organization_id", provider.OrganizationId),
                ("provider", provider.Provider.ToString()), ("service_url", provider.ServiceUrl.AbsoluteUri));
        }

        foreach (var (repository, key, checkoutPath) in _repositories.Values)
        {
            await InsertAsync(transaction, "epic_repositories", cancellationToken,
                ("id", repository.Id), ("organization_id", repository.OrganizationId),
                ("origin", repository.Origin.ToString()), ("legacy_key", key));

            if (repository.ShortName is { } shortName)
            {
                await using var update = transaction.Connection!.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = """
                    UPDATE epic_repositories SET short_name = $shortName
                    WHERE id = $id AND (short_name IS NULL OR short_name = $shortName)
                    """;
                update.Parameters.AddWithValue("$id", repository.Id.ToString("D"));
                update.Parameters.AddWithValue("$shortName", shortName);
                if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
                    throw new InvalidDataException("The import conflicts with an existing repository short name.");
            }

            var assignment = repository.Assignment!;
            await InsertAsync(transaction, "epic_workspace_repositories", cancellationToken,
                ("repository_id", repository.Id), ("workspace_id", assignment.WorkspaceId),
                ("organization_id", repository.OrganizationId), ("checkout_name", assignment.CheckoutName),
                ("checkout_name_key", assignment.CheckoutNameKey), ("checkout_path", checkoutPath));

            for (var ordinal = 0; ordinal < repository.Remotes.Count; ordinal++)
            {
                var remote = repository.Remotes[ordinal];
                await InsertAsync(transaction, "epic_repository_remotes", cancellationToken,
                    ("repository_id", repository.Id), ("ordinal", ordinal), ("organization_id", repository.OrganizationId),
                    ("clone_url", remote.CloneUrl.AbsoluteUri), ("connection_id", remote.HostedTarget?.ConnectionId),
                    ("repository_locator", remote.HostedTarget?.RepositoryLocator));
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private void AddRemotes(GitRepository repository, CatalogRepository? details, Link[] links)
    {
        var linkedUrls = new HashSet<string>(StringComparer.Ordinal);
        foreach (var link in links)
        {
            var url = new Uri(link.RemoteUrl, UriKind.Absolute);
            var route = link.Route;
            if (route is null)
                repository.LinkRemote(url);
            else
            {
                var kind = ParseOrigin(route.ProviderId) switch
                {
                    RepositoryOrigin.AzureDevOps => RemoteProvider.AzureDevOps,
                    RepositoryOrigin.GitHub => RemoteProvider.GitHub,
                    _ => throw new InvalidDataException("A hosted route requires a supported provider.")
                };
                var serviceUrl = new Uri(route.OrganizationUrl, UriKind.Absolute);
                var connectionKey = (kind, serviceUrl.AbsoluteUri.TrimEnd('/'));
                if (!_connections.TryGetValue(connectionKey, out var provider))
                {
                    var identity = $"{repository.OrganizationId:D}|{kind}|{connectionKey.Item2}";
                    var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0, 16));
                    provider = new ProviderConnection(id, repository.OrganizationId, kind, new Uri(connectionKey.Item2));
                    _connections.Add(connectionKey, provider);
                }

                var identityDetails = details?.Identity;
                var sameService = identityDetails?.ProviderId == route.ProviderId
                    && string.Equals(identityDetails?.OrganizationUrl?.TrimEnd('/'), connectionKey.Item2, StringComparison.OrdinalIgnoreCase);
                var project = sameService ? identityDetails?.ProjectId ?? route.Project : route.Project;
                var repo = sameService ? identityDetails?.RepositoryId ?? route.Repository : route.Repository;
                ArgumentException.ThrowIfNullOrWhiteSpace(project);
                ArgumentException.ThrowIfNullOrWhiteSpace(repo);
                repository.LinkHostedRemote(url, provider, JsonSerializer.Serialize(new Locator(project, repo), Json));
            }

            linkedUrls.Add(url.AbsoluteUri);
        }

        foreach (var address in details?.Remotes ?? [])
        {
            var url = new Uri(address, UriKind.Absolute);
            if (linkedUrls.Add(url.AbsoluteUri))
                repository.LinkRemote(url);
        }
    }

    private static RepositoryOrigin ResolveOrigin(CatalogRepository? details, Link[] links)
    {
        if (details?.Identity?.ProviderId is { } provider)
            return ParseOrigin(provider);

        var candidates = links.Select(link => ParseOrigin(link.Route?.ProviderId))
            .Where(origin => origin != RepositoryOrigin.Unknown).Distinct().ToArray();
        return candidates.Length == 1 ? candidates[0] : RepositoryOrigin.Unknown;
    }

    private static RepositoryOrigin ParseOrigin(string? provider) => provider?.ToLowerInvariant() switch
    {
        "ado" or "azuredevops" => RepositoryOrigin.AzureDevOps,
        "github" => RepositoryOrigin.GitHub,
        "local" => RepositoryOrigin.Local,
        _ => RepositoryOrigin.Unknown
    };

    private static async Task InsertAsync(SqliteTransaction transaction, string table, CancellationToken cancellationToken,
        params (string Column, object? Value)[] values)
    {
        await using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        var columns = string.Join(", ", values.Select(value => value.Column));
        var parameters = string.Join(", ", values.Select(value => "$" + value.Column));
        foreach (var (column, value) in values)
            command.Parameters.AddWithValue("$" + column, value is Guid id ? id.ToString("D") : value ?? DBNull.Value);

        command.CommandText = $"INSERT INTO {table} ({columns}) VALUES ({parameters}) ON CONFLICT DO NOTHING";
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 0)
            return;

        var match = string.Join(" AND ", values.Select(value => $"{value.Column} IS ${value.Column}"));
        command.CommandText = $"SELECT 1 FROM {table} WHERE {match}";
        if (await command.ExecuteScalarAsync(cancellationToken) is null)
            throw new InvalidDataException($"The import conflicts with an existing record in {table}.");
    }

    private sealed record Export(int SchemaVersion, WorkspaceEntry[]? Workspaces, CatalogRepository[]? Repositories);
    private sealed record WorkspaceEntry(Guid Id, string Key, string Name, Member[]? Repositories, Link[]? Links);
    private sealed record Member(Guid Id, string Name, string? CacheRepositoryKey, string? CheckoutPath, string? ShortName);
    private sealed record Link(string RemoteUrl, string RepositoryKey, Route? Route);
    private sealed record Route(string? ProviderId, string OrganizationUrl, string Project, string Repository);
    private sealed record CatalogRepository(string Key, Identity? Identity, string[]? Remotes, string? CheckoutPath);
    private sealed record Identity(string? ProviderId, string? OrganizationUrl, string? ProjectId, string? RepositoryId);
    private sealed record Locator(string Project, string Repository);
}
