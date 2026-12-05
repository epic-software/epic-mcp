using System.Diagnostics;
using Epic.Infra.Sqlite;
using Epic.Testing;
using Microsoft.Data.Sqlite;

namespace Epic.Process.Tests;

/// <summary>
/// Keeps release database preparation independent of source tooling.
/// </summary>
[Property("Boundary", "Process")]
[ParallelGroup("Published hosts")]
public sealed class DatabaseToolTests
{
    private static string Sut => Path.Combine(ServerProcess.PublishRoot, "Epic.Database.Migrations.dll");

    /// <summary>
    /// Lets installation and repeated setup use the same shipped migration policy.
    /// </summary>
    [Test]
    [EpicRequirement("installation")]
    public async Task Prepare_CreatesDatabaseAndCanRunAgain()
    {
        // Arrange
        string path = NewPath();

        await RunAsync("prepare", path);
        await RunAsync("prepare", path);

        using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path, SqliteOpenMode.ReadOnly));
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory;";

        // Act
        var actual = (long)command.ExecuteScalar()! > 0;

        // Assert
        await Assert.That(actual).IsTrue();
    }

    /// <summary>
    /// Prevents an online backup from losing committed pages still in the WAL file.
    /// </summary>
    [Test]
    [EpicRequirement("installation")]
    public async Task Copy_IncludesCommittedWalAndRefusesToOverwrite()
    {
        // Arrange
        string source = NewPath();
        string destination = NewPath();
        using var writer = new SqliteConnection(EpicDatabase.ConnectionString(source));
        writer.Open();
        using SqliteCommand write = writer.CreateCommand();
        write.CommandText = "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE Probe(Value TEXT); INSERT INTO Probe VALUES ('retained');";
        write.ExecuteNonQuery();

        // Act
        var actual = File.Exists(source + "-wal");

        // Assert
        await Assert.That(actual).IsTrue();

        await RunAsync("copy", source, destination);
        byte[] before = await File.ReadAllBytesAsync(destination);
        (int exitCode, string error) = await ExecuteAsync("copy", source, destination);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(error).Contains("new destination", StringComparison.Ordinal);
        await Assert.That(await File.ReadAllBytesAsync(destination)).IsEquivalentTo(before, CollectionOrdering.Matching);
        using var reader = new SqliteConnection(EpicDatabase.ConnectionString(destination, SqliteOpenMode.ReadOnly));
        reader.Open();
        using SqliteCommand read = reader.CreateCommand();
        read.CommandText = "SELECT Value FROM Probe;";
        await Assert.That(read.ExecuteScalar()).IsEqualTo("retained");
    }

    /// <summary>
    /// Preserves the first completed backup when two invocations choose the same output.
    /// </summary>
    [Test]
    [EpicRequirement("installation")]
    public async Task Copy_ConcurrentInvocationsPublishOneCompleteSnapshot()
    {
        string destination = NewPath();
        string first = NewPath();
        string second = NewPath();
        CreateSource(first, "first");
        CreateSource(second, "second");

        (int ExitCode, string Error)[] results = await Task.WhenAll(
            ExecuteAsync("copy", first, destination),
            ExecuteAsync("copy", second, destination));

        await Assert.That(results.Count(result => result.ExitCode == 0)).IsEqualTo(1);
        await Assert.That(results.Single(result => result.ExitCode != 0).Error).Contains("new destination", StringComparison.Ordinal);
        using var reader = new SqliteConnection(EpicDatabase.ConnectionString(destination, SqliteOpenMode.ReadOnly));
        reader.Open();
        using SqliteCommand read = reader.CreateCommand();
        read.CommandText = "SELECT Value FROM Probe;";
        await Assert.That(read.ExecuteScalar()).IsEqualTo(results[0].ExitCode == 0 ? "first" : "second");
    }

    private static void CreateSource(string source, string value)
    {
        using var connection = new SqliteConnection(EpicDatabase.ConnectionString(source));
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE Probe(Value TEXT); INSERT INTO Probe VALUES ($value);";
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Makes a bad invocation actionable without creating a database in an accidental directory.
    /// </summary>
    [Test]
    [EpicRequirement("installation")]
    [Arguments("prepare", "relative.db", 1)]
    [Arguments("unknown", "unused", 2)]
    public async Task InvalidArguments_ReturnFailure(string command, string path, int expected)
    {
        // Arrange

        // Act
        (int exitCode, string error) = await ExecuteAsync(command, path);

        // Assert
        await Assert.That(exitCode).IsEqualTo(expected);
        await Assert.That(error).IsNotEmpty();
    }

    private static string NewPath()
    {
        string directory = Path.Combine(PreparedPackages.WorkRoot, "database-tools");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, Guid.NewGuid().ToString("N") + ".db");
    }

    private static async Task RunAsync(params string[] arguments)
    {
        (int exitCode, string error) = await ExecuteAsync(arguments);
        await Assert.That(exitCode == 0).IsTrue().Because(error);
    }

    private static async Task<(int ExitCode, string Error)> ExecuteAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo(ServerProcess.Dotnet)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(Sut);
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        await output;
        return (process.ExitCode, await error);
    }
}
