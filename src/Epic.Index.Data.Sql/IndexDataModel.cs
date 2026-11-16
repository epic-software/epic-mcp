using Epic.Index;
using Epic.Index.Data.Sql.Configurations;
using Epic.Index.Data.Sql.StoredFormats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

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
    /// This configures mappings only. It does not create tables or apply migrations. Every identity of an
    /// Index row is stored as text through <see cref="StoredIdConverter"/>. That rule stands here once and
    /// not in a convention of one context, so the module context and the deployment model both get it and
    /// no configuration can leave a column out.
    /// </remarks>
    public static void Configure(ModelBuilder model)
    {
        model.ApplyConfiguration(new IndexConfiguration());
        model.ApplyConfiguration(new IndexFolderConfiguration());
        model.ApplyConfiguration(new IndexDocumentConfiguration());
        model.ApplyConfiguration(new IndexDocumentPayloadConfiguration());
        model.ApplyConfiguration(new IndexSummaryRequestConfiguration());
        model.ApplyConfiguration(new IndexUploadReceiptConfiguration());
        model.ApplyConfiguration(new DossierConfiguration());
        model.ApplyConfiguration(new DossierRecordingConfiguration());
        model.ApplyConfiguration(new DossierRecordingRevisionConfiguration());
        model.ApplyConfiguration(new DossierStatementRevisionConfiguration());
        model.ApplyConfiguration(new DossierRevisionConfiguration());
        model.ApplyConfiguration(new DossierPageLinkConfiguration());
        model.ApplyConfiguration(new DossierSourceConfiguration());
        StoreIdentitiesAsText(model);
    }

    private static void StoreIdentitiesAsText(ModelBuilder model)
    {
        var converter = new StoredIdConverter();
        // The rows of this assembly only: the deployment model also holds the rows of other modules.
        IMutableProperty[] identities = model.Model.GetEntityTypes()
            .Where(row => row.ClrType.Assembly == typeof(IndexDataModel).Assembly)
            .SelectMany(row => row.GetProperties())
            .Where(property => property.ClrType == typeof(Guid) || property.ClrType == typeof(Guid?))
            .ToArray();
        foreach (IMutableProperty identity in identities)
        {
            identity.SetValueConverter(converter);
        }
    }
}
