using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps code locations and keeps one range per file or archive entry in an implementation update.
/// </summary>
internal sealed class CodeLocationConfiguration : IEntityTypeConfiguration<CodeLocationRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<CodeLocationRow> builder)
    {
        builder.ToTable("DesignerCodeLocations", table => table.HasCheckConstraint("CK_DesignerCodeLocations_Lines",
            "Position >= 0 AND StartLine >= 1 AND EndLine >= StartLine"));
        builder.HasKey(row => new { row.ImplementationUpdateId, row.Position });
        // SQLite treats NULL values as distinct in unique indexes, so direct file ranges need their own key.
        builder.HasIndex(row => new { row.ImplementationUpdateId, row.RelativePath, row.StartLine, row.EndLine })
            .IsUnique().HasFilter("\"ArchiveEntryPath\" IS NULL");
        builder.HasIndex(row => new { row.ImplementationUpdateId, row.RelativePath, row.ArchiveEntryPath, row.StartLine, row.EndLine })
            .IsUnique().HasFilter("\"ArchiveEntryPath\" IS NOT NULL");
        builder.HasOne<BaselineRow>().WithMany().HasForeignKey(row => new { row.ImplementationUpdateId, row.GitRepositorySourceId })
            .HasPrincipalKey(row => new { row.ImplementationUpdateId, row.GitRepositorySourceId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<GitSourceRow>().WithMany().HasForeignKey(row => row.GitRepositorySourceId).OnDelete(DeleteBehavior.Restrict);
    }
}
