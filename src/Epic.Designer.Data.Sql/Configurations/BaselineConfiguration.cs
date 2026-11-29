using Epic.Designer.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.Sql.Configurations;

/// <summary>
/// Maps Git source baselines and keeps each baseline on the source of its implementation update.
/// </summary>
internal sealed class BaselineConfiguration : IEntityTypeConfiguration<BaselineRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<BaselineRow> builder)
    {
        builder.ToTable("DesignerGitSourceBaselines");
        builder.HasKey(row => row.ImplementationUpdateId);
        builder.Property(row => row.ImplementationUpdateId).ValueGeneratedNever();
        builder.HasAlternateKey(row => new { row.ImplementationUpdateId, row.GitRepositorySourceId });
        builder.Property(row => row.ScannedAtUtc).HasConversion(DesignerDataModel.s_instant);
        builder.HasOne<UpdateRow>().WithOne().HasForeignKey<BaselineRow>(row => new { row.ImplementationUpdateId, row.GitRepositorySourceId })
            .HasPrincipalKey<UpdateRow>(row => new { row.Id, row.GitRepositorySourceId }).OnDelete(DeleteBehavior.Restrict);
    }
}
