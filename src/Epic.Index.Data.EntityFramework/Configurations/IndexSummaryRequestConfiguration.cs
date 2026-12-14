using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Lets a new request supersede its document's previous request atomically.
/// </summary>
internal sealed class IndexSummaryRequestConfiguration : IEntityTypeConfiguration<IndexSummaryRequestRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IndexSummaryRequestRow> builder)
    {
        builder.ToTable("IndexSummaryRequests");
        builder.HasKey(row => new { row.WorkspaceId, row.IndexKey, row.DocumentId });
        builder.HasIndex(row => row.RequestId).IsUnique();
        builder.HasOne(row => row.Document).WithOne().HasForeignKey<IndexSummaryRequestRow>(
            row => new { row.WorkspaceId, row.IndexKey, row.DocumentId }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(row => row.Completed).HasDefaultValue(false);
    }
}
