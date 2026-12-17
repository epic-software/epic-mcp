using Epic.Backlog.Data.EntityFramework;
using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.ContractTests.BacklogHistory;

/// <summary>
/// Maps only the ledger, as a host that supplies its own context does.
/// </summary>
internal sealed class LedgerContext(DbContextOptions<LedgerContext> options) : DbContext(options)
{
    /// <inheritdoc />
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) => SqliteStorageConventions.Configure(configurationBuilder);

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder) => BacklogLedger.Configure(modelBuilder);
}
