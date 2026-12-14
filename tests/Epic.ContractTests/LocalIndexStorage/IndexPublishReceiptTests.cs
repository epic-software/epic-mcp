using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Requests;
using Epic.Testing;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests.LocalIndexStorage;

/// <summary>
/// Holds the local SQL storage to the port that keeps the receipt of a publish under its plan, and to the
/// migration that adds its table.
/// </summary>
/// <remarks>
/// A plan is text to the storage: these tests use the form a plan has, and the storage reads nothing out of it.
/// Every call opens the registered port anew, so a receipt that is found was read from the database file.
/// </remarks>
[Property("Requirement", "module-data-sql")]
public sealed class IndexPublishReceiptTests : IDisposable
{
    private const string Migration = "_KeepPublishReceipts";
    private const string Plan = "publish-v1.plain.5DE87EA2F691D7DD@epic://index/10000000-0000-0000-0000-000000000010/research";
    private const string Receipt = """{"requestId":"7f3c1e52-0a4b-4d86-9c11-5e2f8a6b0d37","type":"index.publish","outcome":"applied"}""";
    private const string LaterReceipt = """{"requestId":"c2a9d4f0-6b17-4e3a-8f52-1d0e7b9a4c68","type":"index.publish","outcome":"applied"}""";

    private readonly TemporaryDirectory _directory = new();
    private string Database => Path.Combine(_directory.Path, "epic.db");
    private IndexTestStore Sut => new(Database, new SqliteWorkspaceCatalogQueryService(Database));

    public void Dispose() => _directory.Dispose();

    [Test]
    [EpicRequirement("REQ-C28")]
    public async Task Keep_ThenFind_ReturnsTheReceiptAsItWasKept(CancellationToken cancellationToken)
    {
        // Arrange
        await TestDatabase.CreateAsync(Database, cancellationToken);

        // Act
        string kept = await Sut.KeepAsync(Plan, Receipt, cancellationToken);

        // Assert
        await Assert.That(kept).IsEqualTo(Receipt);
        await Assert.That((await Sut.FindAsync(Plan, cancellationToken))?.Text).IsEqualTo(Receipt);
    }

    [Test]
    [EpicRequirement("REQ-C28")]
    public async Task Find_AnUnreadableEnvelopeReturnsTheDamagedReceiptForClassification(CancellationToken cancellationToken)
    {
        const string Damaged = """["epic-index-publish-receipt-v1","e872f5a21c5858459872d98194f26e23","\ud800"]""";
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await Sut.KeepAsync(Plan, Receipt, cancellationToken);
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            await db.Database.ExecuteSqlAsync($"UPDATE IndexPublishReceipts SET ReceiptJson = {Damaged}", cancellationToken);
        }

        IndexPublishReceipt? kept = await Sut.FindAsync(Plan, cancellationToken);

        await Assert.That(kept!.Text).IsEqualTo(Damaged);
        await Assert.That(kept.Revision).IsEqualTo(Damaged);
        await Assert.That(() => RequestMade.Read(kept.Text)).ThrowsExactly<JsonException>();
        await Assert.That(await Sut.KeepAsync(Plan, LaterReceipt, cancellationToken)).IsEqualTo(Damaged);
    }

    [Test]
    [EpicRequirement("REQ-C28")]
    public async Task Keep_SecondReceiptUnderTheSamePlan_ReturnsTheFirstAndKeepsIt(CancellationToken cancellationToken)
    {
        // Arrange
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await Sut.KeepAsync(Plan, Receipt, cancellationToken);

        // Act
        string kept = await Sut.KeepAsync(Plan, LaterReceipt, cancellationToken);

        // Assert
        await Assert.That(kept).IsEqualTo(Receipt);
        await Assert.That((await Sut.FindAsync(Plan, cancellationToken))?.Text).IsEqualTo(Receipt);
        await Assert.That(await RowsAsync(cancellationToken)).IsEqualTo(1);
    }

    [Test]
    [EpicRequirement("REQ-C28")]
    public async Task Forget_AnObservedReceipt_RemovesOnlyThatRevisionEvenWhenTheNextReceiptHasTheSameText(CancellationToken cancellationToken)
    {
        // Arrange
        string other = Plan.Replace("research", "architecture", StringComparison.Ordinal);
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await Sut.KeepAsync(Plan, Receipt, cancellationToken);
        await Sut.KeepAsync(other, Receipt, cancellationToken);

        IndexPublishReceipt before = (await Sut.FindAsync(Plan, cancellationToken))!;

        // Act
        await Sut.ForgetAsync(Plan, before.Revision, cancellationToken);
        string kept = await Sut.KeepAsync(Plan, Receipt, cancellationToken);
        await Sut.ForgetAsync(Plan, before.Revision, cancellationToken);
        IndexPublishReceipt after = (await Sut.FindAsync(Plan, cancellationToken))!;

        // Assert
        await Assert.That(after.Text).IsEqualTo(kept);
        await Assert.That(after.Revision).IsNotEqualTo(before.Revision);
        await Assert.That((await Sut.FindAsync(other, cancellationToken))?.Text).IsEqualTo(Receipt);
    }

    [Test]
    [EpicRequirement("REQ-C28")]
    public async Task Find_PlanThatWasNeverKept_FindsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await Sut.KeepAsync(Plan, Receipt, cancellationToken);

        // Act
        IndexPublishReceipt? actual = await Sut.FindAsync(Plan.Replace("research", "architecture", StringComparison.Ordinal), cancellationToken);

        // Assert
        await Assert.That(actual).IsNull();
    }

    /// <summary>
    /// The whole text of a plan is its key: the same index with the other choice for a dossier is another plan.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C28")]
    public async Task Keep_PlanWithTheOtherChoiceForTheSameIndex_IsKeptOnItsOwn(CancellationToken cancellationToken)
    {
        // Arrange
        await TestDatabase.CreateAsync(Database, cancellationToken);
        string mine = Plan.Replace(".plain.", ".mine.", StringComparison.Ordinal);
        await Sut.KeepAsync(Plan, Receipt, cancellationToken);

        // Act
        string kept = await Sut.KeepAsync(mine, LaterReceipt, cancellationToken);

        // Assert
        await Assert.That(kept).IsEqualTo(LaterReceipt);
        await Assert.That((await Sut.FindAsync(mine, cancellationToken))?.Text).IsEqualTo(LaterReceipt);
        await Assert.That((await Sut.FindAsync(Plan, cancellationToken))?.Text).IsEqualTo(Receipt);
        await Assert.That(await RowsAsync(cancellationToken)).IsEqualTo(2);
    }

    /// <summary>
    /// The time a receipt was kept is stored as the other times of Index are: integer ticks in UTC.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Keep_StoresTheTimeItWasKeptAsUtcTicks(CancellationToken cancellationToken)
    {
        // Arrange
        await TestDatabase.CreateAsync(Database, cancellationToken);
        var instant = new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.FromHours(2));
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new FixedClock(instant));
        services.AddIndexDataSql(Database);
        await using ServiceProvider provider = services.BuildServiceProvider();

        // Act
        await provider.GetRequiredService<IIndexPublishReceipts>().KeepAsync(Plan, Receipt, cancellationToken);

        // Assert
        await using EpicDbContext db = EpicDbContextFactory.Create(Database);
        await Assert.That(await db.Database.SqlQueryRaw<string>("SELECT typeof(KeptAtUtc) AS Value FROM IndexPublishReceipts")
            .SingleAsync(cancellationToken)).IsEqualTo("integer");
        await Assert.That(await db.Database.SqlQueryRaw<long>("SELECT KeptAtUtc AS Value FROM IndexPublishReceipts")
            .SingleAsync(cancellationToken)).IsEqualTo(instant.UtcTicks);
    }

    [Test]
    public async Task Keep_CallerThatCancelled_StopsWithCancellationAndKeepsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        await TestDatabase.CreateAsync(Database, cancellationToken);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        Func<Task> act = () => Sut.KeepAsync(Plan, Receipt, cancellation.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(await Sut.FindAsync(Plan, cancellationToken)).IsNull();
    }

    /// <summary>
    /// Two callers that keep a receipt under one plan at the same moment both get the one receipt that stays.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Keep_TwoCallersAtTheSameMoment_BothGetTheOneReceiptThatStays(CancellationToken cancellationToken)
    {
        // Arrange
        await TestDatabase.CreateAsync(Database, cancellationToken);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string>[] keeps = [.. new[] { Receipt, LaterReceipt }.Select(receipt => Task.Run(async () =>
        {
            await start.Task;
            return await Sut.KeepAsync(Plan, receipt, cancellationToken);
        }, cancellationToken))];

        // Act
        start.SetResult();
        string[] kept = await Task.WhenAll(keeps);

        // Assert
        string? stays = (await Sut.FindAsync(Plan, cancellationToken))?.Text;
        await Assert.That(stays is Receipt or LaterReceipt).IsTrue();
        await Assert.That(kept[0]).IsEqualTo(stays);
        await Assert.That(kept[1]).IsEqualTo(stays);
        await Assert.That(await RowsAsync(cancellationToken)).IsEqualTo(1);
    }

    /// <summary>
    /// Startup requires the migration of the receipt table, also when every mapped column is there.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task VerifySchema_ReceiptMigrationMissingFromHistory_RefusesIndexStartup(CancellationToken cancellationToken)
    {
        // Arrange
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await IndexSqlRegistration.VerifySchemaAsync(Database, cancellationToken);
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            string migration = db.Database.GetMigrations().Single(id => id.EndsWith(Migration, StringComparison.Ordinal));
            await db.Database.ExecuteSqlAsync($"DELETE FROM __EFMigrationsHistory WHERE MigrationId = {migration}", cancellationToken);
        }

        // Act
        Func<Task> act = () => IndexSqlRegistration.VerifySchemaAsync(Database, cancellationToken).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<SqliteSchemaException>();
    }

    /// <summary>
    /// A database as the build before this table left it is refused at startup until it is prepared. Preparation
    /// adds the table and keeps the indexes that were there.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Prepare_DatabaseFromBeforeTheReceiptTable_IsRefusedUntilPreparedAndKeepsItsIndexes(CancellationToken cancellationToken)
    {
        // Arrange: an index is stored, and the database goes back to the migration before the table.
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        await Sut.CreateIndexAsync(new KnowledgeIndex(CatalogSeed.Workspace, "research", "Research", ""), cancellationToken);
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            string[] migrations = [.. db.Database.GetMigrations()];
            int own = Array.FindIndex(migrations, id => id.EndsWith(Migration, StringComparison.Ordinal));
            await db.GetService<IMigrator>().MigrateAsync(migrations[own - 1], cancellationToken);
        }

        // Act
        Func<Task> startup = () => IndexSqlRegistration.VerifySchemaAsync(Database, cancellationToken).AsTask();

        // Assert
        await Assert.That(startup).ThrowsExactly<SqliteSchemaException>();
        await Assert.That(await TablesAsync(cancellationToken)).IsEqualTo(0);

        await EpicDatabaseMigrator.ApplyAsync(Database, cancellationToken);

        await IndexSqlRegistration.VerifySchemaAsync(Database, cancellationToken);
        await Assert.That(await TablesAsync(cancellationToken)).IsEqualTo(1);
        IndexEntry retained = await Assert.That((await Sut.CatalogAsync(cancellationToken)).Indexes).HasSingleItem();
        await Assert.That(retained.ShortKey).IsEqualTo("research");
        await Assert.That(await Sut.KeepAsync(Plan, Receipt, cancellationToken)).IsEqualTo(Receipt);
        await Assert.That((await Sut.FindAsync(Plan, cancellationToken))?.Text).IsEqualTo(Receipt);
    }

    private async Task<int> RowsAsync(CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(Database);
        return await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexPublishReceipts").SingleAsync(cancellationToken);
    }

    // The number of tables with the name of the receipt table: one, or none before its migration.
    private async Task<int> TablesAsync(CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(Database);
        return await db.Database.SqlQueryRaw<int>(
            "SELECT count(*) AS Value FROM sqlite_schema WHERE type = 'table' AND name = 'IndexPublishReceipts'").SingleAsync(cancellationToken);
    }

    /// <summary>
    /// Supplies a controlled clock for the time a receipt is kept.
    /// </summary>
    private sealed class FixedClock(DateTimeOffset instant) : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => instant;
    }
}
