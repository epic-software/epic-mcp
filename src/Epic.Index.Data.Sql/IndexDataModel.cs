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
    public static void Configure(ModelBuilder model)
    {
        model.ApplyConfiguration(new IndexConfiguration());
        model.ApplyConfiguration(new IndexFolderConfiguration());
        model.ApplyConfiguration(new IndexDocumentConfiguration());
        model.ApplyConfiguration(new IndexDocumentPayloadConfiguration());
        model.ApplyConfiguration(new IndexSummaryRequestConfiguration());
        model.ApplyConfiguration(new IndexUploadReceiptConfiguration());
        model.ApplyConfiguration(new IndexPublishReceiptConfiguration());
        model.ApplyConfiguration(new DossierConfiguration());
        model.ApplyConfiguration(new DossierRecordingConfiguration());
        model.ApplyConfiguration(new DossierRecordingRevisionConfiguration());
        model.ApplyConfiguration(new DossierStatementRevisionConfiguration());
        model.ApplyConfiguration(new DossierRevisionConfiguration());
        model.ApplyConfiguration(new DossierPageLinkConfiguration());
        model.ApplyConfiguration(new DossierSourceConfiguration());
        SqliteGuidConverter.KeepSuppliedIdentities(model, typeof(IndexDataModel).Assembly);
    }
}
