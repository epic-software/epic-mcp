using Epic.Database.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Epic.ContractTests;

public sealed class ReviewMappingTests
{
    [Fact, Trait("Requirement", "database-review-format")]
    public async Task Migration_RejectsExistingReviewEvidenceBeforeChangingItsStorage()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await using var db = EpicDbContextFactory.Create(path);
        var previous = db.Database.GetMigrations().TakeWhile(migration => !migration.EndsWith("_MapReviewAggregates", StringComparison.Ordinal)).Last();
        await db.GetService<IMigrator>().MigrateAsync(previous);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO Repositories (RepositoryId, OrganizationId, Origin) VALUES ('retained-repository', 'organization', 'Local');
            INSERT INTO ContentRevisions (RepositoryId, RepositoryKey, RevisionId, EvidenceSchemaVersion, Title,
                ShortDescription, Severity, EvidencePayloadJson, ReportBytes, DigestSha256)
            VALUES ('retained-repository', 'repo', 'r1', 1, 'Retained evidence', 'Description', 'major', X'7B7D', X'',
                '0000000000000000000000000000000000000000000000000000000000000000');
            """);
        var error = await Assert.ThrowsAsync<SqliteException>(() => EpicDatabaseMigrator.ApplyAsync(path).AsTask());
        Assert.Contains("Prepare a fresh Epic database", error.Message);
        Assert.Equal("Retained evidence", await db.Database.SqlQueryRaw<string>("SELECT Title AS Value FROM ContentRevisions").SingleAsync());
        Assert.Equal(previous, (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM pragma_table_info('ContentRevisions') WHERE name = 'ContentJson'").SingleAsync());
    }
}
