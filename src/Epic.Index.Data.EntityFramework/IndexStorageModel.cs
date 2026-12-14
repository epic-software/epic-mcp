using Epic.Index.Data.EntityFramework.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.EntityFramework;

/// <summary>
/// The tables of the indexes, their documents and their dossiers, the same for every database.
/// </summary>
public static class IndexStorageModel
{
    /// <summary>
    /// Adds the tables to a model.
    /// </summary>
    /// <param name="model">The model of the context or of the migrations of a storage.</param>
    /// <remarks>
    /// The identities of the rows are supplied by the application. A storage keeps its database from generating them,
    /// and adds the conventions and the tables that are its own.
    /// </remarks>
    public static void Configure(ModelBuilder model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.ApplyConfiguration(new IndexConfiguration());
        model.ApplyConfiguration(new IndexFolderConfiguration());
        model.ApplyConfiguration(new IndexDocumentConfiguration());
        model.ApplyConfiguration(new IndexUploadReceiptConfiguration());
        model.ApplyConfiguration(new DossierConfiguration());
        model.ApplyConfiguration(new DossierRecordingConfiguration());
        model.ApplyConfiguration(new DossierRecordingRevisionConfiguration());
        model.ApplyConfiguration(new DossierStatementRevisionConfiguration());
        model.ApplyConfiguration(new DossierRevisionConfiguration());
        model.ApplyConfiguration(new DossierPageLinkConfiguration());
        model.ApplyConfiguration(new DossierSourceConfiguration());
    }

    /// <summary>
    /// Adds the table that keeps the bytes of documents, for a storage that commits them with their document.
    /// </summary>
    /// <param name="model">A model that has the tables of <see cref="Configure"/>.</param>
    /// <remarks>A storage that keeps the bytes elsewhere leaves the table out.</remarks>
    public static void ConfigureDocumentPayloads(ModelBuilder model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.ApplyConfiguration(new IndexDocumentPayloadConfiguration());
    }

    /// <summary>
    /// Adds the table of the summary reservations, for a storage that serves summaries of documents.
    /// </summary>
    /// <param name="model">A model that has the tables of <see cref="Configure"/>.</param>
    public static void ConfigureSummaryRequests(ModelBuilder model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.ApplyConfiguration(new IndexSummaryRequestConfiguration());
    }
}
