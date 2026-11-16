using System.Reflection;
using Epic.Database.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Xunit;

namespace Epic.ContractTests;

// Throwaway probe for a model change: writes the EF models and their DDL to files for a before and after comparison. Delete after use.
public sealed class IsqlModelProbeTests
{
    [Fact]
    public async Task DumpModels()
    {
        string target = Environment.GetEnvironmentVariable("ISQL_MODEL_DUMP") ?? throw new InvalidOperationException("Set ISQL_MODEL_DUMP.");
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        Type contextType = Assembly.Load("Epic.Index.Data.Sql").GetType("Epic.Index.Data.Sql.IndexDbContext", throwOnError: true)!;
        MethodInfo create = contextType.GetMethod("Create", BindingFlags.NonPublic | BindingFlags.Static)!;
        using (var runtime = (DbContext)create.Invoke(null, [path, SqliteOpenMode.ReadWrite])!)
        {
            File.WriteAllText(target + ".runtime-model.txt", runtime.Model.ToDebugString(MetadataDebugStringOptions.LongDefault));
            File.WriteAllText(target + ".runtime-ddl.sql", runtime.Database.GenerateCreateScript());
        }

        await using EpicDbContext deployment = EpicDbContextFactory.Create(path);
        File.WriteAllText(target + ".deployment-model.txt", deployment.Model.ToDebugString(MetadataDebugStringOptions.LongDefault));
        File.WriteAllText(target + ".deployment-ddl.sql", deployment.Database.GenerateCreateScript());
    }
}
