using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Keeps one payload per document and removes it with the document.
/// </summary>
internal sealed class IndexDocumentPayloadConfiguration : IEntityTypeConfiguration<IndexDocumentPayloadRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IndexDocumentPayloadRow> builder)
    {
        builder.ToTable("IndexDocumentPayloads");
        builder.HasKey(row => new { row.WorkspaceId, row.IndexKey, row.DocumentId });
        builder.HasOne(row => row.Document).WithOne().HasForeignKey<IndexDocumentPayloadRow>(
            row => new { row.WorkspaceId, row.IndexKey, row.DocumentId });
    }
}
