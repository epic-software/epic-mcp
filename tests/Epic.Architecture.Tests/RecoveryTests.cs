using System.Text.Json;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Boundary", "Process")]
[Collection(PublishedPackagesCollection.Name)]
public sealed class RecoveryTests
{
    /// <summary>
    /// Discards a successful response after commit, then reconciles in a fresh process.
    /// This does not simulate an uncertain SQLite commit or an external system.
    /// </summary>
    [Fact, Trait("Requirement", "finding-recovery")]
    public async Task Register_AfterCommittedResponseIsDiscarded_ReconcilesOneIdentityAfterRestart()
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");
        Dictionary<string, object?> input = CompositionCases.ValidArguments("findings_register");
        string committedId;
        string committedAt;
        await using (ServerProcess first = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: new() { ["EPIC_DATABASE"] = path }, seedCatalog: true))
        {
            CallToolResult discarded = await first.Client.CallToolAsync("findings_register", input);
            Assert.False(discarded.IsError == true);
            JsonElement rows = await first.ActionJsonAsync("reviews.query", new { text = "Title 31" });
            JsonElement stored = Assert.Single(rows.EnumerateArray());
            committedId = stored.GetProperty("id").GetString()!;
            committedAt = stored.GetProperty("registeredAt").GetString()!;
        }
        await using ServerProcess subject = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: new() { ["EPIC_DATABASE"] = path }, seedCatalog: true);

        CallToolResult replay = await subject.Client.CallToolAsync("findings_register", input);
        Assert.False(replay.IsError == true);
        using var resultJson = JsonDocument.Parse(Assert.Single(replay.Content.OfType<TextContentBlock>()).Text);
        JsonElement result = resultJson.RootElement;

        Assert.Equal(committedId, result.GetProperty("id").GetString());
        Assert.Equal(committedAt, result.GetProperty("registeredAt").GetString());
        Assert.Equal("operation-29", result.GetProperty("operationKey").GetString());
        Assert.Equal("Title 31", result.GetProperty("title").GetString());
        Assert.Equal("Description 43", result.GetProperty("description").GetString());
    }

    [Fact, Trait("Requirement", "finding-process-replay")]
    public async Task Register_TwoPublishedHostsReconcileTheSameOperation()
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path };
        await using ServerProcess first = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: environment, seedCatalog: true);
        await using ServerProcess second = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: environment, seedCatalog: true);
        var input = CompositionCases.ValidArguments("findings_register")["request"]!;

        JsonElement[] results = await Task.WhenAll(first.ActionJsonAsync("reviews.register", input), second.ActionJsonAsync("reviews.register", input));

        Assert.Equal(results[0].GetProperty("id").GetString(), results[1].GetProperty("id").GetString());
        Assert.Equal(results[0].GetProperty("registeredAt").GetString(), results[1].GetProperty("registeredAt").GetString());
        Assert.Single((await second.ActionJsonAsync("reviews.query", new { })).EnumerateArray());
    }

    [Theory, Trait("Requirement", "finding-startup-empty")]
    [InlineData(null)]
    [InlineData("true")]
    public async Task Initialize_StartsEmptyEvenWithTheFormerDemoSetting(string? seed)
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");
        var environment = new Dictionary<string, string?>
        {
            ["EPIC_DATABASE"] = path,
            ["MCP_FINDINGS_SEED_DEMO"] = seed
        };
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await using ServerProcess host = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: environment, seedCatalog: true);
            JsonElement rows = await host.ActionJsonAsync("reviews.query", new { });
            Assert.Empty(rows.EnumerateArray());
        }
    }

    [Fact, Trait("Requirement", "database-preparation")]
    public async Task DatabasePreparation_PreparesWholeSchemaBeforeMcpStartsAndCanBeRerun()
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");

        await Task.WhenAll(
            Task.Run(() => ServerProcess.PrepareDatabaseAsync(path)),
            Task.Run(() => ServerProcess.PrepareDatabaseAsync(path)));
        await ServerProcess.PrepareDatabaseAsync(path);

        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString()))
        {
            await connection.OpenAsync();
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM Workspaces";
            Assert.Equal(0L, await command.ExecuteScalarAsync());
            command.CommandText = "SELECT count(*) FROM IndexDocuments";
            Assert.Equal(0L, await command.ExecuteScalarAsync());
            command.CommandText = "SELECT count(*) FROM WorkspacePullRequestReviews";
            Assert.Equal(0L, await command.ExecuteScalarAsync());
            command.CommandText = "PRAGMA journal_mode";
            Assert.Equal("wal", await command.ExecuteScalarAsync());
        }

        await using ServerProcess host = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: new() { ["EPIC_DATABASE"] = path }, seedCatalog: true);
        JsonElement rows = await host.ActionJsonAsync("reviews.query", new { });
        Assert.Empty(rows.EnumerateArray());
    }

    [Theory, Trait("Requirement", "database-physical-schema")]
    [InlineData("IndexSummaryRequests", "index", "reviews,workspace,workspace-catalog")]
    [InlineData("WorkspacePullRequestReviews", "reviews,workspace-catalog", "workspace,index")]
    [InlineData("PullRequests", "reviews,workspace-catalog", "workspace,index")]
    [InlineData("FindingRegistrationReceipts", "reviews,workspace-catalog", "workspace,index")]
    public async Task Initialize_MissingTableBlocksOnlyTheFeatureThatNeedsIt(string table, string affected, string unaffected)
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");
        await PrepareWithoutTableAsync(path, table);

        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path };
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync(affected, ServerProcess.PublishRoot, environment);
        Assert.Equal(1, result.ExitCode);
        Assert.Contains($"Missing database column {table}.", result.Error, StringComparison.Ordinal);

        await using ServerProcess server = await ServerProcess.StartAsync(unaffected, extra: environment);
        JsonElement initialized = (await server.ProbeAsync()).GetProperty("initializationCounts");
        foreach (var module in unaffected.Split(','))
        {
            Assert.Equal(1, initialized.GetProperty(module).GetInt32());
        }
    }

    [Theory, Trait("Requirement", "selection"), Trait("Requirement", "database-physical-schema")]
    [InlineData("SettingsDocuments", "index")]
    [InlineData("ConfigurationSpecs", "index")]
    [InlineData("Workspaces", "reviews,workspace-catalog")]
    [InlineData("WorkspaceRepositories", "index")]
    [InlineData("Repositories", "")]
    public async Task Initialize_MissingWorkspaceTable_BlocksHostBeforeTransport(string table, string selection)
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");
        await PrepareWithoutTableAsync(path, table);

        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync(selection, ServerProcess.PublishRoot,
            new() { ["EPIC_DATABASE"] = path });

        Assert.Equal(1, result.ExitCode);
        Assert.Contains($"Missing database column {table}.", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    [Fact, Trait("Requirement", "finding-startup")]
    public async Task Initialize_CorruptDatabaseBlocksPublishedHostReadiness()
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, new byte[1024]);

        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync("reviews,workspace-catalog", ServerProcess.PublishRoot,
            new() { ["EPIC_DATABASE"] = path });

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("MOD030:", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }
    private static async Task PrepareWithoutTableAsync(string path, string table)
    {
        await ServerProcess.PrepareDatabaseAsync(path);
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false
        }.ToString());
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"DROP TABLE {table}";
        await command.ExecuteNonQueryAsync();
    }
}
