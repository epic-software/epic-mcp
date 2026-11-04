using System.Text.Json;
using Epic.Application.Findings;
using Epic.Domain.Reviews.PullRequest;
using Epic.Labs.Findings;
using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Epic.Infra.Sql.Legacy;
using Epic.Mcp;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "labs-workspace-storage")]
public sealed class WorkspacePersistenceTests
{
    [Fact]
    public async Task Import_ReplaysIntoTheSameDatabaseAsFindingsAndRollsBackConflicts()
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        var source = Path.Combine(directory.Path, "workspaces.json");
        var organization = Guid.NewGuid();
        var checkoutPath = Path.Combine(directory.Path, "hosted");
        var payload = $$$"""
            {
              "schemaVersion": 4,
              "workspaces": [{
                "id": "10000000-0000-0000-0000-000000000001", "key": "team", "name": "Team",
                "repositories": [
                  {"id": "20000000-0000-0000-0000-000000000001", "name": "Hosted", "cacheRepositoryKey": "hosted", "checkoutPath": {{{JsonSerializer.Serialize(checkoutPath)}}}},
                  {"id": "20000000-0000-0000-0000-000000000002", "name": "Local", "cacheRepositoryKey": "local"}
                ],
                "links": [{
                  "remoteUrl": "https://dev.azure.com/team/project/_git/hosted", "repositoryKey": "hosted",
                  "route": {"providerId": "ado", "organizationUrl": "https://dev.azure.com/team", "project": "project", "repository": "hosted"}
                }]
              }],
              "repositories": [
                {"key": "hosted", "identity": {"providerId": "ado", "organizationUrl": "https://dev.azure.com/team", "projectId": "p1", "repositoryId": "r1"}},
                {"key": "local", "identity": {"providerId": "local"}}
              ]
            }
            """;
        await File.WriteAllTextAsync(source, payload);
        var preview = await LegacyWorkspaceImport.ReadAsync(source, organization);
        Assert.False(File.Exists(database));
        Assert.Equal(2, preview.RepositoryCount);

        await EpicDatabaseMigrator.ApplyAsync(database);
        var services = new ServiceCollection();
        FindingsModule.ConfigureServices(services, database);
        await using var provider = services.BuildServiceProvider();
        var url = new Uri("https://dev.azure.com/team/project/_git/hosted/pullrequest/21");
        var observation = new PullRequest(new("ado", "https://dev.azure.com/team", "r1"), 21, null, null,
            "refs/heads/topic", null, "Review", "open", false, null, null, null, url, DateTimeOffset.UtcNow);
        var finding = await provider.GetRequiredService<FindingService>().RegisterAsync(
            new("workspace-test", "Retained Finding", "Description", "owner", "hosted", "r1", 1, "major", "", PullRequest: observation),
            CancellationToken.None);
        await preview.ApplyAsync(database);
        await preview.ApplyAsync(database);

        var review = provider.GetRequiredService<IWorkspaceReviewCatalog>();
        var hosted = Assert.Single(await review.ReadAsync(CancellationToken.None), item => item.RepositoryName == "Hosted");
        var pullRequest = Assert.Single(hosted.PullRequests);
        Assert.Equal(21L, pullRequest.Number);
        Assert.Equal(url.AbsoluteUri, pullRequest.WebUrl);
        Assert.Equal(finding.Id, Assert.Single(pullRequest.Findings).Id);
        Assert.Equal(url.AbsoluteUri, Assert.Single(await review.ReadFindingsAsync(CancellationToken.None)).PullRequestUrl);

        await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(database));
        await connection.OpenAsync();
        Assert.Equal(finding.Id, await ScalarAsync(connection, "SELECT finding_id FROM findings"));
        var checkouts = await WorkspaceSqlQuery.ListAsync(database, organization);
        Assert.Equal(new[] { "Hosted", "Local" }, checkouts.Select(item => item.CheckoutName));
        Assert.All(checkouts, item => Assert.Equal("team", item.Code));
        Assert.Equal(checkoutPath, checkouts[0].CheckoutPath);
        Assert.Null(checkouts[1].CheckoutPath);
        Assert.Empty(await WorkspaceSqlQuery.ListAsync(database, Guid.NewGuid()));
        Assert.Equal("Local", await ScalarAsync(connection, """
            SELECT r.origin FROM epic_repositories r JOIN epic_workspace_repositories a ON a.repository_id = r.id
            WHERE a.checkout_name = 'Local'
            """));
        Assert.Equal("r1", await ScalarAsync(connection, "SELECT json_extract(repository_locator, '$.repository') FROM epic_repository_remotes"));
        await Assert.ThrowsAsync<SqliteException>(() => ScalarAsync(connection, """
            INSERT INTO epic_workspace_repositories
            SELECT repository_id, workspace_id, organization_id, 'Other', 'OTHER' FROM epic_workspace_repositories LIMIT 1
            """));

        await File.WriteAllTextAsync(source, payload.Replace("""
            "workspaces": [{
            """, """
            "workspaces": [
              {"id": "10000000-0000-0000-0000-000000000002", "key": "other", "name": "Other"},
              {
            """).Replace("\"name\": \"Team\"", "\"name\": \"Changed\""));
        var conflict = await LegacyWorkspaceImport.ReadAsync(source, organization);
        await Assert.ThrowsAsync<InvalidDataException>(() => conflict.ApplyAsync(database));
        Assert.Equal(1L, await ScalarAsync(connection, "SELECT count(*) FROM epic_workspaces"));
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }
}
