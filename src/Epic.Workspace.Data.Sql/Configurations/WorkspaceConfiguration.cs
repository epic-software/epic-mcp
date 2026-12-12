using Epic.Workspace.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql.Configurations;

/// <summary>
/// Maps workspaces and lets the same workspace code exist in different organizations.
/// </summary>
internal sealed class WorkspaceConfiguration : IEntityTypeConfiguration<WorkspaceRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceRow> builder)
    {
        builder.ToTable("Workspaces");
        builder.HasKey(row => row.WorkspaceId);
        builder.Property<long>("DeletionRevision").HasDefaultValue(0L).ValueGeneratedOnAddOrUpdate();
        builder.HasAlternateKey(row => new { row.WorkspaceId, row.OrganizationId });
        builder.HasIndex(row => new { row.OrganizationId, row.Code }).IsUnique();
    }
}
