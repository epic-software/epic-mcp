using Epic.Configuration;
using Epic.Infra.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Epic.ContractTests;

public sealed class SettingsPersistenceTests
{
    [Fact]
    public async Task Settings_PersistOrganizationAndMaximumWritingStyleAcrossContexts()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var organization = new Uri("https://dev.azure.com/contoso");
        var style = "Use short sentences.\r\n".PadRight(1000, 'x');
        await using (var db = EpicDbContextFactory.Create(path))
        {
            var settings = await db.Set<AzureDevOpsSettings>().SingleAsync();
            Assert.Null(settings.AzureDevOpsOrganizationUrl);
            Assert.Equal("", settings.AzureDevOpsCommentWritingStyle);
            settings.ConfigureAzureDevOps(organization, style);
            await db.SaveChangesAsync();
        }
        await using var reopened = EpicDbContextFactory.Create(path);
        var retained = await reopened.Set<AzureDevOpsSettings>().SingleAsync();
        Assert.Equal(organization, retained.AzureDevOpsOrganizationUrl);
        Assert.Equal(style, retained.AzureDevOpsCommentWritingStyle);
    }

    [Fact]
    public async Task Settings_DatabaseRejectsOversizedStyleAndAdditionalSettingsRows()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        await using var db = EpicDbContextFactory.Create(path);
        var settings = await db.Set<AzureDevOpsSettings>().SingleAsync();
        db.Entry(settings).Property(x => x.AzureDevOpsCommentWritingStyle).CurrentValue = new string('x', 1001);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(275, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
        db.ChangeTracker.Clear();
        var additional = new AzureDevOpsSettings();
        db.Entry(additional).Property(x => x.Id).CurrentValue = 2;
        db.Add(additional);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        Assert.Equal("", (await db.Set<AzureDevOpsSettings>().SingleAsync()).AzureDevOpsCommentWritingStyle);
    }
}
