using System.Diagnostics;
using Epic.Infra.Sqlite;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Epic.Process.Tests;

/// <summary>
/// Keeps release database preparation independent of source tooling.
/// </summary>
[Trait("Boundary", "Process")]
[Collection(PreparedPackagesCollection.Name)]
public sealed class DatabaseToolTests
{
    /// <summary>
    /// Lets installation and repeated setup use the same shipped migration policy.
    /// </summary>
    [Fact]
    [EpicRequirement("installation")]
    public async Task Prepare_CreatesDatabaseAndCanRunAgain()
    {
        string path = NewPath();

        await RunAsync("prepare", path);
        await RunAsync("prepare", path);

        using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path, SqliteOpenMode.ReadOnly));
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory;";
        Assert.True((long)command.ExecuteScalar()! > 0);
    }

    /// <summary>
    /// Prevents an online backup from losing committed pages still in the WAL file.
    /// </summary>
    [Fact]
    [EpicRequirement("installation")]
    public async Task Copy_IncludesCommittedWalAndRefusesToOverwrite()
    {
        string source = NewPath();
        string destination = NewPath();
        using var writer = new SqliteConnection(EpicDatabase.ConnectionString(source));
        writer.Open();
        using SqliteCommand write = writer.CreateCommand();
        write.CommandText = "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE Probe(Value TEXT); INSERT INTO Probe VALUES ('retained');";
        write.ExecuteNonQuery();
        Assert.True(File.Exists(source + "-wal"));

        await RunAsync("copy", source, destination);
        byte[] before = await File.ReadAllBytesAsync(destination);
        (int exitCode, string error) = await ExecuteAsync("copy", source, destination);

        Assert.Equal(1, exitCode);
        Assert.Contains("new destination", error, StringComparison.Ordinal);
        Assert.Equal(before, await File.ReadAllBytesAsync(destination));
        using var reader = new SqliteConnection(EpicDatabase.ConnectionString(destination, SqliteOpenMode.ReadOnly));
        reader.Open();
        using SqliteCommand read = reader.CreateCommand();
        read.CommandText = "SELECT Value FROM Probe;";
        Assert.Equal("retained", read.ExecuteScalar());
    }

    /// <summary>
    /// Makes a bad invocation actionable without creating a database in an accidental directory.
    /// </summary>
    [Theory]
    [EpicRequirement("installation")]
    [InlineData("prepare", "relative.db", 1)]
    [InlineData("unknown", "unused", 2)]
    public async Task InvalidArguments_ReturnFailure(string command, string path, int expected)
    {
        (int exitCode, string error) = await ExecuteAsync(command, path);

        Assert.Equal(expected, exitCode);
        Assert.NotEmpty(error);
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
        Assert.True(exitCode == 0, error);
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
        start.ArgumentList.Add(Path.Combine(ServerProcess.PublishRoot, "Epic.Database.Migrations.dll"));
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
