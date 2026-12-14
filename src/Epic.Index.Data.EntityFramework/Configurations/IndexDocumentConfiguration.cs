using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Prevents a document from pointing at a folder in another index.
/// </summary>
internal sealed class IndexDocumentConfiguration : IEntityTypeConfiguration<IndexDocumentRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IndexDocumentRow> builder)
    {
        builder.ToTable("IndexDocuments", table => table.HasCheckConstraint("CK_IndexDocuments_Size", "Size BETWEEN 0 AND 10485760"));
        builder.HasKey(row => new { row.WorkspaceId, row.IndexKey, row.DocumentId });
        builder.HasIndex(row => new { row.FolderId, row.FileNameKey }).IsUnique();
        builder.HasOne<IndexFolderRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.IndexKey, row.FolderId })
            .HasPrincipalKey(folder => new { folder.WorkspaceId, folder.IndexKey, folder.FolderId }).OnDelete(DeleteBehavior.Restrict);
    }
}
