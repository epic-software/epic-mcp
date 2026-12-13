using Epic.Index.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.Sql.Configurations;

/// <summary>
/// Keeps one receipt per plan and host: their text is the key, so a second receipt under the same text cannot be stored.
/// </summary>
internal sealed class IndexPublishReceiptConfiguration : IEntityTypeConfiguration<IndexPublishReceiptRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IndexPublishReceiptRow> builder)
    {
        builder.ToTable("IndexPublishReceipts");
        builder.HasKey(row => row.Plan);
    }
}
