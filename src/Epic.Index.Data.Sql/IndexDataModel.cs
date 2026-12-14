using Epic.Index.Data.EntityFramework;
using Epic.Index.Data.Sql.Configurations;
using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Publishes this owner's mapping to deployment tooling without loading another module's model.
/// </summary>
public static class IndexDataModel
{
    /// <summary>
    /// Applies only this owner's tables and relationships.
    /// </summary>
    /// <param name="model">The model builder used by this module or the deployment migration model.</param>
    /// <remarks>
    /// The tables every storage of the indexes has come from <see cref="IndexStorageModel"/>. Next to them this SQLite model adds the table
    /// of document bytes and the table of summary reservations, and a table of its own for the receipts of publishes.
    /// </remarks>
    public static void Configure(ModelBuilder model)
    {
        IndexStorageModel.Configure(model);
        IndexStorageModel.ConfigureDocumentPayloads(model);
        IndexStorageModel.ConfigureSummaryRequests(model);
        model.ApplyConfiguration(new IndexPublishReceiptConfiguration());
        SqliteGuidConverter.KeepSuppliedIdentities(model, typeof(IndexStorageModel).Assembly);
        SqliteGuidConverter.KeepSuppliedIdentities(model, typeof(IndexDataModel).Assembly);
    }
}
