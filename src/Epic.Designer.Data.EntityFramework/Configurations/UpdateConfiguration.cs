using Epic.Designer.Data.EntityFramework.Rows;
using Epic.Designer.Data.EntityFramework.StoredFormats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps implementation updates and keeps one sequence per step requirement, source and reference.
/// </summary>
internal sealed class UpdateConfiguration : IEntityTypeConfiguration<UpdateRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<UpdateRow> builder)
    {
        builder.ToTable("DesignerImplementationUpdates", table =>
        {
            table.HasCheckConstraint("CK_DesignerImplementationUpdates_Sequence", "Sequence > 0");
            table.HasCheckConstraint("CK_DesignerImplementationUpdates_Assessment",
                StoredAssessment.Constraint);
        });
        builder.Property(row => row.Assessment).HasConversion<StoredAssessment>();
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.HasAlternateKey(row => new { row.Id, row.GitRepositorySourceId });
        builder.HasIndex(row => new { row.WorkspaceId, row.RequestId }).IsUnique();
        builder.HasIndex(row => new { row.WorkspaceId, row.StepId, row.RequirementId, row.GitRepositorySourceId, row.RefName, row.Sequence }).IsUnique();
        builder.HasOne<StepRequirementRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.StepId, row.RequirementId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<GitSourceRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.GitRepositorySourceId })
            .HasPrincipalKey(row => new { row.WorkspaceId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
