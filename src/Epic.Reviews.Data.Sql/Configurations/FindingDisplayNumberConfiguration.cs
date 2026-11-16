using Epic.Reviews.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql.Configurations;

/// <summary>
/// Maps the database-assigned display numbers of Findings.
/// </summary>
internal sealed class FindingDisplayNumberConfiguration : IEntityTypeConfiguration<FindingDisplayNumberRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FindingDisplayNumberRow> builder)
    {
        builder.ToTable("FindingDisplayNumbers");
        builder.HasKey(row => row.Number);
        builder.HasOne<FindingRow>().WithOne(finding => finding.DisplayNumber)
            .HasForeignKey<FindingDisplayNumberRow>(row => row.FindingId);
    }
}
