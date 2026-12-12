using Epic.Designer.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Revalidates local provider membership after hosted reads and before storing their results.
/// </summary>
internal static class DesignerProviderMembership
{
    /// <summary>
    /// Checks the provider connection assignments on the workflow's writer connection.
    /// </summary>
    internal static void Require(DesignerDbContext db, Guid workspaceId, Guid connectionId)
    {
        if (!db.Database.SqlQuery<int>($"""
            SELECT 1 AS Value FROM WorkspaceProviderConnections
            WHERE WorkspaceId = {workspaceId.ToString("D")} AND ConnectionId = {connectionId.ToString("D")}
            """).Any())
        {
            throw new DesignerNotFoundException("The provider connection is no longer available in this workspace.");
        }
    }
}
