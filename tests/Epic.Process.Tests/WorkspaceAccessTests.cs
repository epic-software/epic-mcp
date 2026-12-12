using System.Text.Json;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

/// <summary>
/// Verifies that the published host applies the operator's workspace limit across its modules.
/// </summary>
[Property("Boundary", "Process")]
[Property("Requirement", "workspace-access")]
[ParallelGroup("Published hosts")]
public sealed class WorkspaceAccessTests
{
    private static string Sut => ServerProcess.PublishRoot;

    private const string Organization = "99b7162e-af26-46ca-90bf-1c4b4363538a";
    private const string Modules = "reviews,index,workspace-catalog";

    /// <summary>
    /// Arranges two workspaces through an unlimited host, then reads them through a host limited to one.
    /// </summary>
    [Test]
    public async Task AllowedWorkspaces_LimitedHost_HidesOtherWorkspacesAcrossModules()
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
        await TestDatabase.CreateAsync(path);
        (Guid Workspace, Guid Repository, string Name)[] arranged =
        [
            (Guid.NewGuid(), Guid.NewGuid(), "permitted"),
            (Guid.NewGuid(), Guid.NewGuid(), "hidden")
        ];
        await ArrangeAsync(path, arranged);

        // Act
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path };

        // Assert
        await using (ServerProcess open = await ServerProcess.StartAsync(Modules, Sut, extra: environment))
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
                await Assert.That(created.IsError == true).IsFalse();
            }

            await Assert.That((await open.ActionJsonAsync("reviews.query", new { })).GetArrayLength()).IsEqualTo(2);
        }

        (Guid permitted, _, _) = arranged[0];
        (Guid hidden, Guid hiddenRepository, _) = arranged[1];
        environment["MCP_ALLOWED_WORKSPACES"] = permitted.ToString("D");
        await using ServerProcess subject = await ServerProcess.StartAsync(Modules, Sut, extra: environment);

        JsonElement workspaces = (await subject.Client.CallToolAsync("workspace_catalog")).StructuredContent!.Value.GetProperty("workspaces");
        await Assert.That((workspaces.EnumerateArray().Single()).GetProperty("id").GetGuid()).IsEqualTo(permitted);
        JsonElement launch = (await subject.Client.CallToolAsync("epic_open", new Dictionary<string, object?> { ["module"] = "index" })).StructuredContent!.Value;
        await Assert.That(launch.GetProperty("workspaces").EnumerateArray().Single().GetProperty("id").GetGuid()).IsEqualTo(permitted);
        await Assert.That(launch.GetProperty("workspaceId").GetGuid()).IsEqualTo(permitted);
        JsonElement finding = await Assert.That((await subject.ActionJsonAsync("reviews.query", new { })).EnumerateArray()).HasSingleItem();
        await Assert.That(finding.GetProperty("title").GetString()).IsEqualTo("Finding permitted");
        JsonElement catalog = (await subject.Client.CallToolAsync("index_catalog")).StructuredContent!.Value;
        await Assert.That((catalog.GetProperty("workspaces").EnumerateArray().Single()).GetProperty("id").GetGuid()).IsEqualTo(permitted);
        await Assert.That((catalog.GetProperty("indexes").EnumerateArray().Single()).GetProperty("workspaceId").GetGuid()).IsEqualTo(permitted);
        CallToolResult sources = await subject.Client.CallToolAsync("index_sources",
            new Dictionary<string, object?> { ["workspaceId"] = permitted, ["shortKey"] = "research" });
        await Assert.That(sources.StructuredContent!.Value.GetProperty("folders").GetArrayLength()).IsEqualTo(0);
        CallToolResult rejectedSources = await subject.Client.CallToolAsync("index_sources",
            new Dictionary<string, object?> { ["workspaceId"] = hidden, ["shortKey"] = "research" });
        await Assert.That(rejectedSources.IsError).IsTrue();
        CallToolResult rejected = await subject.Client.CallToolAsync("reviews_finding_register",
            new Dictionary<string, object?> { ["request"] = Finding("another", hiddenRepository) });
        await Assert.That(rejected.IsError).IsTrue();
    }

    /// <summary>
    /// A list the host cannot read completely must stop startup instead of serving every workspace.
    /// </summary>
    [Test]
    public async Task AllowedWorkspaces_InvalidEntry_RefusesToStart()
    {
        // Arrange

        // Act
        (int exitCode, string error, _) = await ServerProcess.FailedStartAsync(Modules,
            extra: new() { ["MCP_ALLOWED_WORKSPACES"] = Guid.NewGuid().ToString("D") + ",not-a-workspace" });

        // Assert
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(error).Contains("MOD020");
    }

    /// <summary>
    /// Browser startup preserves the effective child policy, including an empty allowlist.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task BrowserLauncher_WorkspacePolicy_RestrictsTheChildCatalog(bool denyAll, CancellationToken cancellationToken)
    {
        // Arrange
        var database = Path.Combine(PreparedPackages.WorkRoot, $"browser-policy-{Guid.NewGuid():N}.db");
        await TestDatabase.CreateAsync(database, cancellationToken);
        var permitted = Guid.NewGuid();
        await ArrangeAsync(database,
        [
            (permitted, Guid.NewGuid(), "permitted"),
            (Guid.NewGuid(), Guid.NewGuid(), "hidden")
        ]);
        string allowlist = denyAll ? "" : permitted.ToString("D");
        await using BrowserAppProcess browser = await BrowserAppProcess.StartAsync(database, allowlist, cancellationToken);

        // Act
        JsonElement result = await browser.CallToolAsync("workspace_open", new { }, cancellationToken);

        // Assert
        await Assert.That(result.TryGetProperty("isError", out JsonElement error) && error.GetBoolean()).IsFalse();
        JsonElement workspaces = result.GetProperty("structuredContent").GetProperty("workspaces");
        if (denyAll)
        {
            await Assert.That(workspaces.EnumerateArray()).IsEmpty();
        }
        else
        {
            await Assert.That((workspaces.EnumerateArray().Single()).GetProperty("id").GetGuid()).IsEqualTo(permitted);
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
                INSERT INTO Repositories (RepositoryId, OrganizationId, OwnerWorkspaceId, Origin) VALUES ($repository, $organization, $workspace, 'Local');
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
