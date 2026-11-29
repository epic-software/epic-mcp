using Epic.Designer.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.Sql.Configurations;

/// <summary>
/// Maps process steps and keeps each step under a flow of its own workspace and domain.
/// </summary>
internal sealed class StepConfiguration : IEntityTypeConfiguration<StepRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<StepRow> builder)
    {
        builder.ToTable("DesignerProcessSteps", table => table.HasCheckConstraint("CK_DesignerProcessSteps_Position", "Position >= 0"));
        builder.HasKey(row => new { row.WorkspaceId, row.Id });
        builder.Property(row => row.RetiredAtUtc).HasConversion(DesignerDataModel.s_instant);
        builder.HasOne<FlowRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.DomainId, row.ProcessFlowId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
