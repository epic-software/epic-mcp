using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Enforces folder ownership and name uniqueness in the selected index.
/// </summary>
internal sealed class IndexFolderConfiguration : IEntityTypeConfiguration<IndexFolderRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IndexFolderRow> builder)
    {
        builder.ToTable("IndexFolders");
        builder.HasKey(row => row.FolderId);
        builder.HasAlternateKey(row => new { row.WorkspaceId, row.IndexKey, row.FolderId });
        builder.HasIndex(row => new { row.WorkspaceId, row.IndexKey, row.NameKey }).IsUnique();
        builder.HasOne<IndexRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.IndexKey }).OnDelete(DeleteBehavior.Restrict);
    }
}
