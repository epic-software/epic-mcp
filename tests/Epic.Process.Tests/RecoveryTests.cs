using System.Text.Json;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[Property("Boundary", "Process")]
[ParallelGroup("Published hosts")]
public sealed class RecoveryTests
{
    private static string Sut => ServerProcess.PublishRoot;

    /// <summary>
    /// Discards a successful response after commit, then reconciles in a fresh process.
    /// This does not simulate an uncertain SQLite commit or an external system.
    /// </summary>
    [Test, Property("Requirement", "finding-recovery")]
    public async Task Register_AfterCommittedResponseIsDiscarded_ReconcilesOneIdentityAfterRestart()
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
        Dictionary<string, object?> input = CompositionCases.ValidArguments("reviews_finding_register");
        string committedId;

        // Act
        string committedAt;

        // Assert
        await using (ServerProcess first = await ServerProcess.StartAsync("reviews,workspace-catalog", Sut, extra: new() { ["EPIC_DATABASE"] = path }, seedCatalog: true))
        {
            CallToolResult discarded = await first.Client.CallToolAsync("reviews_finding_register", input);
            await Assert.That(discarded.IsError == true).IsFalse();
            JsonElement rows = await first.ActionJsonAsync("reviews.query", new { text = "Title 31" });
            JsonElement stored = await Assert.That(rows.EnumerateArray()).HasSingleItem();
            committedId = stored.GetProperty("id").GetString()!;
            committedAt = stored.GetProperty("registeredAt").GetString()!;
        }
        await using ServerProcess subject = await ServerProcess.StartAsync("reviews,workspace-catalog", Sut, extra: new() { ["EPIC_DATABASE"] = path }, seedCatalog: true);

        CallToolResult replay = await subject.Client.CallToolAsync("reviews_finding_register", input);
        await Assert.That(replay.IsError == true).IsFalse();
        JsonElement result = JsonSerializer.Deserialize<JsonElement>((await Assert.That(replay.Content.OfType<TextContentBlock>()).HasSingleItem()).Text);

        await Assert.That(result.GetProperty("id").GetString()).IsEqualTo(committedId);
        await Assert.That(result.GetProperty("registeredAt").GetString()).IsEqualTo(committedAt);
        await Assert.That(result.GetProperty("operationKey").GetString()).IsEqualTo("operation-29");
        await Assert.That(result.GetProperty("title").GetString()).IsEqualTo("Title 31");
        await Assert.That(result.GetProperty("description").GetString()).IsEqualTo("Description 43");
    }

    [Test, Property("Requirement", "finding-process-replay")]
    public async Task Register_TwoPublishedHostsReconcileTheSameOperation()
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path };
        await using ServerProcess first = await ServerProcess.StartAsync("reviews,workspace-catalog", Sut, extra: environment, seedCatalog: true);
        await using ServerProcess second = await ServerProcess.StartAsync("reviews,workspace-catalog", Sut, extra: environment, seedCatalog: true);
        var input = CompositionCases.ValidArguments("reviews_finding_register")["request"]!;

        JsonElement[] results = await Task.WhenAll(first.ActionJsonAsync("reviews.register", input), second.ActionJsonAsync("reviews.register", input));

        // Act
        var actual = results[1].GetProperty("id").GetString();

        // Assert
        await Assert.That(actual).IsEqualTo(results[0].GetProperty("id").GetString());
        await Assert.That(results[1].GetProperty("registeredAt").GetString()).IsEqualTo(results[0].GetProperty("registeredAt").GetString());
        await Assert.That((await second.ActionJsonAsync("reviews.query", new { })).EnumerateArray()).HasSingleItem();
    }

    [Test, Property("Requirement", "finding-startup-empty")]
    [Arguments(null)]
    [Arguments("true")]
    public async Task Initialize_StartsEmptyEvenWithTheFormerDemoSetting(string? seed)
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");

        // Act
        var environment = new Dictionary<string, string?>
        {
            ["EPIC_DATABASE"] = path,
            ["MCP_FINDINGS_SEED_DEMO"] = seed
        };

        // Assert
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await using ServerProcess host = await ServerProcess.StartAsync("reviews,workspace-catalog", Sut, extra: environment, seedCatalog: true);
            JsonElement rows = await host.ActionJsonAsync("reviews.query", new { });
            await Assert.That(rows.EnumerateArray()).IsEmpty();
        }
    }

    [Test, Property("Requirement", "database-preparation")]
    public async Task DatabasePreparation_PreparesWholeSchemaBeforeMcpStartsAndCanBeRerun()
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");

        await Task.WhenAll(
            Task.Run(() => ServerProcess.PrepareDatabaseAsync(path)),
            Task.Run(() => ServerProcess.PrepareDatabaseAsync(path)));

        // Act
        await ServerProcess.PrepareDatabaseAsync(path);

        // Assert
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
            await Assert.That(await command.ExecuteScalarAsync()).IsEqualTo(0L);
            command.CommandText = "SELECT count(*) FROM IndexDocuments";
            await Assert.That(await command.ExecuteScalarAsync()).IsEqualTo(0L);
            command.CommandText = "SELECT count(*) FROM WorkspacePullRequestReviews";
            await Assert.That(await command.ExecuteScalarAsync()).IsEqualTo(0L);
            command.CommandText = "PRAGMA journal_mode";
            await Assert.That(await command.ExecuteScalarAsync()).IsEqualTo("wal");
        }

        await using ServerProcess host = await ServerProcess.StartAsync("reviews,workspace-catalog", Sut, extra: new() { ["EPIC_DATABASE"] = path }, seedCatalog: true);
        JsonElement rows = await host.ActionJsonAsync("reviews.query", new { });
        await Assert.That(rows.EnumerateArray()).IsEmpty();
    }

    [Test, Property("Requirement", "database-physical-schema")]
    [Arguments("IndexSummaryRequests", "index", "reviews,workspace,workspace-catalog")]
    [Arguments("WorkspacePullRequestReviews", "reviews,workspace-catalog", "workspace,index")]
    public async Task Initialize_MissingTableBlocksOnlyTheFeatureThatNeedsIt(string table, string affected, string unaffected)
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
        await PrepareWithoutTableAsync(path, table);

        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path };

        // Act
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync(affected, Sut, environment);

        // Assert
        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(result.Error).Contains($"Missing database column {table}.", StringComparison.Ordinal);

        await using ServerProcess server = await ServerProcess.StartAsync(unaffected, extra: environment);
        JsonElement initialized = (await server.ProbeAsync()).GetProperty("initializationCounts");
        foreach (var module in unaffected.Split(','))
        {
            await Assert.That(initialized.GetProperty(module).GetInt32()).IsEqualTo(1);
        }
    }

    [Test, Property("Requirement", "selection"), Property("Requirement", "database-physical-schema")]
    [Arguments("Workspaces", "reviews,workspace-catalog")]
    [Arguments("SettingsDocuments", "index")]
    public async Task Initialize_MissingRequiredTable_BlocksHostBeforeTransport(string table, string selection)
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
        await PrepareWithoutTableAsync(path, table);

        // Act
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync(selection, Sut,
            new() { ["EPIC_DATABASE"] = path });

        // Assert
        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(result.Error).Contains($"Missing database column {table}.", StringComparison.Ordinal);
        await Assert.That(result.Output).IsEmpty();
    }

    [Test, Property("Requirement", "finding-startup")]
    public async Task Initialize_CorruptDatabaseBlocksPublishedHostReadiness()
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, new byte[1024]);

        // Act
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync("reviews,workspace-catalog", Sut,
            new() { ["EPIC_DATABASE"] = path });

        // Assert
        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(result.Error).Contains("MOD030:", StringComparison.Ordinal);
        await Assert.That(result.Output).IsEmpty();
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
