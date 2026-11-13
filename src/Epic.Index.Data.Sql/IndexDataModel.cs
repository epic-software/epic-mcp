using Epic.Index;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Publishes this owner mapping to deployment tooling without loading another module model.
/// </summary>
public static class IndexDataModel
{
    /// <summary>
    /// Applies only this owner tables and relationships.
    /// </summary>
    /// <param name="model">The model builder used by this module or the deployment migration model.</param>
    /// <remarks>This configures mappings only. It does not create tables or apply migrations.</remarks>
    public static void Configure(ModelBuilder model)
    {
        model.ApplyConfiguration(new IndexConfiguration());
        model.ApplyConfiguration(new IndexFolderConfiguration());
        model.ApplyConfiguration(new IndexDocumentConfiguration());
        model.ApplyConfiguration(new IndexDocumentPayloadConfiguration());
        model.ApplyConfiguration(new IndexSummaryRequestConfiguration());
        model.ApplyConfiguration(new IndexUploadReceiptConfiguration());
        DossierSchema.Configure(model);
    }
}
