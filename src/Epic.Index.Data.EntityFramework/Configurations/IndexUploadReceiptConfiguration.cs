using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Keeps a replay identity and its document in the same owner transaction.
/// </summary>
internal sealed class IndexUploadReceiptConfiguration : IEntityTypeConfiguration<IndexUploadReceiptRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IndexUploadReceiptRow> builder)
    {
        builder.ToTable("IndexUploadReceipts");
        builder.HasKey(row => row.UploadId);
        builder.HasIndex(row => new { row.WorkspaceId, row.RequestId }).IsUnique();
        builder.HasOne<IndexDocumentRow>().WithMany()
            .HasForeignKey(row => new { row.WorkspaceId, row.IndexKey, row.DocumentId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
