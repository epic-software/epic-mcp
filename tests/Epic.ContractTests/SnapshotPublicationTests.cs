using System.ComponentModel;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;

namespace Epic.ContractTests;

/// <summary>
/// Checks publication after both candidate snapshots are complete.
/// </summary>
public sealed class SnapshotPublicationTests
{
    /// <summary>
    /// Keeps the winner's database when two completed snapshots try to claim one filename.
    /// </summary>
    [Test]
    public async Task Publish_CompletedSnapshots_OnlyOneClaimsDestination()
    {
        using var directory = new TemporaryDirectory();
        string destination = Path.Combine(directory.Path, "backup.db");
        string[] labels = ["first", "second"];
        foreach (string label in labels)
        {
            using var connection = new SqliteConnection(ConnectionString(Path.Combine(directory.Path, label + ".db")));
            connection.Open();
            using SqliteCommand insert = connection.CreateCommand();
            insert.CommandText = "CREATE TABLE Probe(Value TEXT); INSERT INTO Probe VALUES ($label);";
            insert.Parameters.AddWithValue("$label", label);
            insert.ExecuteNonQuery();
        }

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool>[] attempts = labels.Select(async label =>
        {
            await start.Task;
            try
            {
                SnapshotPublication.Publish(Path.Combine(directory.Path, label + ".db"), destination);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }).ToArray();
        start.SetResult();
        bool[] results = await Task.WhenAll(attempts);

        await Assert.That(results.Count(won => won)).IsEqualTo(1);
        using var reader = new SqliteConnection(ConnectionString(destination, SqliteOpenMode.ReadOnly));
        reader.Open();
        using SqliteCommand read = reader.CreateCommand();
        read.CommandText = "SELECT Value FROM Probe;";
        await Assert.That(read.ExecuteScalar()).IsEqualTo(labels[Array.IndexOf(results, true)]);
    }

    /// <summary>
    /// Exposes the destination and native failure when Unix cannot claim the backup name.
    /// </summary>
    [Test]
    public async Task Publish_MissingSnapshot_ReportsThePublicationFailure()
    {
        using var directory = new TemporaryDirectory();
        string destination = Path.Combine(directory.Path, "backup.db");
        Action publish = () => SnapshotPublication.Publish(Path.Combine(directory.Path, "missing.db"), destination);

        if (OperatingSystem.IsWindows())
        {
            await Assert.That(publish).ThrowsExactly<FileNotFoundException>();
            return;
        }

        IOException error = (await Assert.That(publish).ThrowsExactly<IOException>())!;
        await Assert.That(error.InnerException).IsTypeOf<Win32Exception>();
        await Assert.That(error.Message).Contains(destination, StringComparison.Ordinal);
        await Assert.That(error.Message).Contains(error.InnerException!.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Keeps the publication error visible when the staged path cannot be deleted.
    /// </summary>
    [Test]
    public async Task CleanUp_DeleteFails_PreservesThePrimaryFailure()
    {
        using var directory = new TemporaryDirectory();
        using var diagnostics = new StringWriter();
        var primary = new ArgumentException("Copy needs an existing source and a new destination.");
        Action publish = () =>
        {
            try
            {
                throw primary;
            }
            finally
            {
                SnapshotPublication.CleanUp(directory.Path, diagnostics);
            }
        };

        await Assert.That(publish).ThrowsExactly<ArgumentException>();
        await Assert.That(diagnostics.ToString()).Contains("Could not remove temporary backup", StringComparison.Ordinal);
        await Assert.That(diagnostics.ToString()).Contains(directory.Path, StringComparison.Ordinal);
    }

    private static string ConnectionString(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate) =>
        new SqliteConnectionStringBuilder(EpicDatabase.ConnectionString(path, mode)) { Pooling = false }.ConnectionString;
}
