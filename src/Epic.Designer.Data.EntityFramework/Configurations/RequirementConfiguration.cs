using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps requirements and keeps one requirement per ID in a workspace.
/// </summary>
internal sealed class RequirementConfiguration : IEntityTypeConfiguration<RequirementRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<RequirementRow> builder)
    {
        builder.ToTable("DesignerRequirements");
        builder.HasKey(row => new { row.WorkspaceId, row.Id });
    }
}
