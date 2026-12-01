using Epic.Designer.Data.Sql.Rows;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Shares row mapping and tracked merges across workflow stores.
/// </summary>
internal static class DesignerRows
{
    /// <summary>
    /// Maps a domain row to its definition, including review status and version.
    /// </summary>
    internal static DomainDefinition ToDomain(DomainRow row) =>
        new(row.Id, row.WorkspaceId, row.Name, row.Purpose, row.Scope, row.Exclusions, row.Notes, row.ReviewStatus, row.Version);

    /// <summary>
    /// Updates one tracked row or adds it when the key is new.
    /// </summary>
    internal static void Put<T>(DesignerDbContext db, T row, params object[] key) where T : class
    {
        if (db.Set<T>().Find(key) is T current)
        {
            db.Entry(current).CurrentValues.SetValues(row);
            return;
        }

        db.Add(row);
    }
}
