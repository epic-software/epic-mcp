using Epic.Workspace.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql.Configurations;

/// <summary>
/// Keeps the workspace exclusion marker independent of the catalog entry it protects.
/// </summary>
internal sealed class WorkspaceDeletionOperationConfiguration : IEntityTypeConfiguration<WorkspaceDeletionOperationRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceDeletionOperationRow> builder)
    {
        builder.ToTable("WorkspaceDeletionOperations", table =>
            table.HasCheckConstraint("CK_WorkspaceDeletionOperations_Phase", "Phase IN (0, 1, 2, 3, 4)"));
        builder.HasKey(row => row.OperationId);
        builder.HasIndex(row => row.WorkspaceId).IsUnique().HasFilter("Phase IN (0, 1, 2)");
        builder.HasIndex(row => row.Folder).IsUnique().HasFilter("Folder IS NOT NULL AND Phase IN (0, 1, 2)");
    }
}
