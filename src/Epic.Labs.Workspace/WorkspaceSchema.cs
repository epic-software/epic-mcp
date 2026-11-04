using System.Text.Json;
using Epic.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Labs.Workspace;

/// <summary>Prepares only the Domain tables in the shared Epic database.</summary>
internal static class WorkspaceSchema
{
    /// <summary>Seeds a new model once and opens existing version 3 models in place.</summary>
    internal static async Task InitializeAsync(WorkspaceDbContext db, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(db.Database.GetDbConnection().DataSource)!);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "PRAGMA user_version";
        var version = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        if (version == 0)
        {
            await db.Database.ExecuteSqlRawAsync(WorkspaceAssets.Read("schema.sql"), cancellationToken);
            var seed = JsonSerializer.Deserialize<WorkspaceSnapshot>(WorkspaceAssets.Read("seed.json"), ModuleContract.Json)!;
            var definitions = JsonSerializer.Deserialize<WorkspaceSnapshot>(WorkspaceAssets.Read("finding-model.json"), ModuleContract.Json)!;
            db.AddRange(seed.BoundedContexts);
            db.AddRange(seed.Concepts.Concat(definitions.Concepts).GroupBy(concept => concept.Id).Select(group => group.Last()));
            db.AddRange(definitions.Relationships);
            await db.SaveChangesAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync("PRAGMA user_version = 3", cancellationToken);
        }
        else if (version != 3)
        {
            throw new InvalidOperationException($"Unsupported Workspace database version {version}. Workspace requires version 3 or a new model.");
        }
        await transaction.CommitAsync(cancellationToken);
    }
}
