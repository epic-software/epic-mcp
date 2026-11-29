using Epic.Designer.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.Sql.Configurations;

/// <summary>
/// Maps step requirements and keeps the step and the requirement inside one workspace.
/// </summary>
internal sealed class StepRequirementConfiguration : IEntityTypeConfiguration<StepRequirementRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<StepRequirementRow> builder)
    {
        builder.ToTable("DesignerStepRequirements");
        builder.HasKey(row => new { row.WorkspaceId, row.StepId, row.RequirementId });
        builder.Property(row => row.UnlinkedAtUtc).HasConversion(DesignerDataModel.s_instant);
        builder.HasOne<StepRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.StepId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RequirementRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.RequirementId }).OnDelete(DeleteBehavior.Restrict);
    }
}
