using System.Text.Json;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Process.Tests;

/// <summary>
/// Verifies that the published host applies the operator's workspace limit across its modules.
/// </summary>
[Trait("Boundary", "Process")]
[Trait("Requirement", "workspace-access")]
[Collection(PreparedPackagesCollection.Name)]
public sealed class WorkspaceAccessTests
{
    private const string Organization = "99b7162e-af26-46ca-90bf-1c4b4363538a";
    private const string Modules = "reviews,index,workspace-catalog";

    /// <summary>
    /// Arranges two workspaces through an unlimited host, then reads them through a host limited to one.
    /// </summary>
    [Fact]
    public async Task AllowedWorkspaces_LimitedHost_HidesOtherWorkspacesAcrossModules()
    {
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
        await ServerProcess.PrepareDatabaseAsync(path);
        (Guid Workspace, Guid Repository, string Name)[] arranged =
        [
            (Guid.NewGuid(), Guid.NewGuid(), "permitted"),
            (Guid.NewGuid(), Guid.NewGuid(), "hidden")
        ];
        await ArrangeAsync(path, arranged);
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path };
        await using (ServerProcess open = await ServerProcess.StartAsync(Modules, extra: environment))
        {
            foreach ((Guid workspace, Guid repository, string name) in arranged)
            {
                await open.ActionJsonAsync("reviews.register", Finding(name, repository));
                CallToolResult created = await open.Client.CallToolAsync("index_create", new Dictionary<string, object?>
                {
                    ["workspaceId"] = workspace,
                    ["shortKey"] = "research",
                    ["title"] = "Research " + name,
                    ["description"] = ""
                });
                Assert.False(created.IsError == true);
            }

            Assert.Equal(2, (await open.ActionJsonAsync("reviews.query", new { })).GetArrayLength());
        }

        (Guid permitted, _, _) = arranged[0];
        (_, Guid hiddenRepository, _) = arranged[1];
        environment["MCP_ALLOWED_WORKSPACES"] = permitted.ToString("D");
        await using ServerProcess subject = await ServerProcess.StartAsync(Modules, extra: environment);

        JsonElement workspaces = (await subject.Client.CallToolAsync("workspace_catalog")).StructuredContent!.Value.GetProperty("workspaces");
        Assert.Equal(permitted, Assert.Single(workspaces.EnumerateArray()).GetProperty("id").GetGuid());
        JsonElement finding = Assert.Single((await subject.ActionJsonAsync("reviews.query", new { })).EnumerateArray());
        Assert.Equal("Finding permitted", finding.GetProperty("title").GetString());
        JsonElement catalog = (await subject.Client.CallToolAsync("index_catalog")).StructuredContent!.Value;
        Assert.Equal(permitted, Assert.Single(catalog.GetProperty("workspaces").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(permitted, Assert.Single(catalog.GetProperty("indexes").EnumerateArray()).GetProperty("workspaceId").GetGuid());
        CallToolResult rejected = await subject.Client.CallToolAsync("findings_register",
            new Dictionary<string, object?> { ["request"] = Finding("another", hiddenRepository) });
        Assert.True(rejected.IsError);
    }

    /// <summary>
    /// A list the host cannot read completely must stop startup instead of serving every workspace.
    /// </summary>
    [Fact]
    public async Task AllowedWorkspaces_InvalidEntry_RefusesToStart()
    {
        (int exitCode, string error, _) = await ServerProcess.FailedStartAsync(Modules,
            extra: new() { ["MCP_ALLOWED_WORKSPACES"] = Guid.NewGuid().ToString("D") + ",not-a-workspace" });

        Assert.Equal(1, exitCode);
        Assert.Contains("MOD020", error);
    }

    /// <summary>
    /// Browser startup preserves the effective child policy, including an empty allowlist.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BrowserLauncher_WorkspacePolicy_RestrictsTheChildCatalog(bool denyAll)
    {
        var database = Path.Combine(PreparedPackages.WorkRoot, $"browser-policy-{Guid.NewGuid():N}.db");
        await ServerProcess.PrepareDatabaseAsync(database);
        var permitted = Guid.NewGuid();
        await ArrangeAsync(database,
        [
            (permitted, Guid.NewGuid(), "permitted"),
            (Guid.NewGuid(), Guid.NewGuid(), "hidden")
        ]);
        string allowlist = denyAll ? "" : permitted.ToString("D");
        await using BrowserAppProcess browser = await BrowserAppProcess.StartAsync(database, allowlist, TestContext.Current.CancellationToken);

        JsonElement result = await browser.CallToolAsync("workspace_open", new { }, TestContext.Current.CancellationToken);

        Assert.False(result.TryGetProperty("isError", out JsonElement error) && error.GetBoolean());
        JsonElement workspaces = result.GetProperty("structuredContent").GetProperty("workspaces");
        if (denyAll)
        {
            Assert.Empty(workspaces.EnumerateArray());
        }
        else
        {
            Assert.Equal(permitted, Assert.Single(workspaces.EnumerateArray()).GetProperty("id").GetGuid());
        }
    }

    private static object Finding(string name, Guid repository) => new
    {
        operationKey = "operation-" + name,
        title = "Finding " + name,
        shortDescription = "Description " + name,
        ownerReference = "owner",
        repositoryId = repository,
        repositoryKey = "repo",
        revisionId = "revision-" + name,
        evidenceSchemaVersion = 1,
        severity = "High",
        reportBase64 = ""
    };

    private static async Task ArrangeAsync(string path, (Guid Workspace, Guid Repository, string Name)[] arranged)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        await db.OpenAsync();
        foreach ((Guid workspace, Guid repository, string name) in arranged)
        {
            await using SqliteCommand command = db.CreateCommand();
            command.CommandText = """
                INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES ($workspace, $organization, $name, $name);
                INSERT INTO Repositories (RepositoryId, OrganizationId, Origin) VALUES ($repository, $organization, 'Local');
                INSERT INTO WorkspaceRepositories (RepositoryId, WorkspaceId, OrganizationId, CheckoutName, CheckoutNameKey)
                VALUES ($repository, $workspace, $organization, $name, upper($name));
                """;
            command.Parameters.AddWithValue("$workspace", workspace.ToString("D"));
            command.Parameters.AddWithValue("$repository", repository.ToString("D"));
            command.Parameters.AddWithValue("$organization", Organization);
            command.Parameters.AddWithValue("$name", name);
            await command.ExecuteNonQueryAsync();
        }
    }
}
