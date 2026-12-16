using System.Linq.Expressions;
using Epic.Designer.Data.EntityFramework;
using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Supplies one Designer-owned model for runtime and deployment.
/// </summary>
public static class DesignerDataModel
{
    // The white-space characters that the placement check trims from a name, as SQLite's char() writes them.
    private const string WhiteSpace =
        "char(9,10,11,12,13,32,133,160,5760,8192,8193,8194,8195,8196,8197,8198,8199,8200,8201,8202,8232,8233,8239,8287,12288)";

    /// <summary>
    /// Configures Designer's tables, keys and source constraints.
    /// </summary>
    /// <remarks>
    /// The tables every storage of Designer has come from <see cref="DesignerStorageModel"/>. This SQLite model adds,
    /// through the public methods of that model only, what is written in SQLite's SQL: the <c>NOCASE</c> collation of
    /// the names of concepts and fields, and the check that keeps the placement of a scenario complete, which trims
    /// names with <c>trim</c> and <c>char</c>.
    /// </remarks>
    public static void Configure(ModelBuilder model)
    {
        DesignerStorageModel.Configure(model);
        DesignerStorageModel.UseNameCollation(model, "NOCASE");
        DesignerStorageModel.AddPlacementCheck(model,
            "((Section IS NULL AND SectionGroup IS NULL AND SectionOrder IS NULL AND Position IS NULL AND IsGroupOverview = 0) " +
            "OR (Section IS NOT NULL AND SectionOrder IS NOT NULL AND SectionOrder >= 0 AND Position IS NOT NULL AND Position >= 0)) " +
            "AND IsGroupOverview IN (0, 1) AND (IsGroupOverview = 0 OR (" +
            "Section IS NOT NULL AND trim(Section, " + WhiteSpace + ") <> '' " +
            "AND SectionGroup IS NOT NULL AND trim(SectionGroup, " + WhiteSpace + ") <> ''))");
        SqliteGuidConverter.KeepSuppliedIdentities(model, typeof(DesignerStorageModel).Assembly);
    }

    /// <summary>
    /// Connects Designer ownership to the principals supplied by the deployment model.
    /// </summary>
    public static void ConfigureOwnership(ModelBuilder model, ISqliteForeignKeyTarget workspace, ISqliteForeignKeyTarget providerConnection)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(providerConnection);
        DesignerStorageModel.ConfigureOwnership(model, new OwnerKey(workspace), new OwnerKey(providerConnection));
    }

    // Adds the foreign key of a Designer row to the principal that the deployment model chose.
    private sealed class OwnerKey(ISqliteForeignKeyTarget target) : IDesignerOwnerKey
    {
        public void Reference<TDependent>(EntityTypeBuilder<TDependent> dependent, Expression<Func<TDependent, object?>> foreignKey)
            where TDependent : class => target.Reference(dependent, foreignKey);
    }
}
