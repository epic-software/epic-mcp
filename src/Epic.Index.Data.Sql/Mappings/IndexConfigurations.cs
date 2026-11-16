using Epic.Index;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Identifies an index within its owning workspace.
/// </summary>
internal sealed record IndexRow(string WorkspaceId, string IndexKey, string Title, string Description);

/// <summary>
/// Retains a case-insensitive folder name inside an index.
/// </summary>
internal sealed record IndexFolderRow(string FolderId, string WorkspaceId, string IndexKey, string Name, string NameKey);

/// <summary>
/// Keeps document lists independent of stored Markdown bytes.
/// </summary>
internal sealed record IndexDocumentRow(string WorkspaceId, string IndexKey, string DocumentId, string FolderId,
    string OriginalFileName, string FileNameKey, string Title, string Description, long Size, string Digest);

/// <summary>
/// Stores exact uploaded bytes under the immutable document identity.
/// </summary>
internal sealed record IndexDocumentPayloadRow(string WorkspaceId, string IndexKey, string DocumentId, byte[] MarkdownBytes);

/// <summary>
/// Ties an agent request to the exact document selected by the user.
/// </summary>
internal sealed record IndexSummaryRequestRow(string WorkspaceId, string IndexKey, string DocumentId,
    string RequestId, bool SuggestTitle, bool Completed);

/// <summary>
/// Scopes each index key to its owning workspace.
/// </summary>
internal sealed class IndexConfiguration : IEntityTypeConfiguration<IndexRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IndexRow> builder)
    {
        builder.ToTable("Indexes");
        builder.HasKey(x => new { x.WorkspaceId, x.IndexKey });
    }
}

/// <summary>
/// Enforces folder ownership and name uniqueness in the selected index.
/// </summary>
internal sealed class IndexFolderConfiguration : IEntityTypeConfiguration<IndexFolderRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IndexFolderRow> builder)
    {
        builder.ToTable("IndexFolders");
        builder.HasKey(x => x.FolderId);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.IndexKey, x.FolderId });
        builder.HasIndex(x => new { x.WorkspaceId, x.IndexKey, x.NameKey }).IsUnique();
        builder.HasOne<IndexRow>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.IndexKey }).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Prevents a document from pointing at a folder in another index.
/// </summary>
internal sealed class IndexDocumentConfiguration : IEntityTypeConfiguration<IndexDocumentRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IndexDocumentRow> builder)
    {
        builder.ToTable("IndexDocuments", table => table.HasCheckConstraint("CK_IndexDocuments_Size", "Size BETWEEN 0 AND 10485760"));
        builder.HasKey(x => new { x.WorkspaceId, x.IndexKey, x.DocumentId });
        builder.HasIndex(x => new { x.FolderId, x.FileNameKey }).IsUnique();
        builder.HasOne<IndexFolderRow>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.IndexKey, x.FolderId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.IndexKey, x.FolderId }).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Keeps one payload per document and removes it with the document.
/// </summary>
internal sealed class IndexDocumentPayloadConfiguration : IEntityTypeConfiguration<IndexDocumentPayloadRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IndexDocumentPayloadRow> builder)
    {
        builder.ToTable("IndexDocumentPayloads");
        builder.HasKey(x => new { x.WorkspaceId, x.IndexKey, x.DocumentId });
        builder.HasOne<IndexDocumentRow>().WithOne().HasForeignKey<IndexDocumentPayloadRow>(
            x => new { x.WorkspaceId, x.IndexKey, x.DocumentId });
    }
}

/// <summary>
/// Lets a new request supersede its document's previous request atomically.
/// </summary>
internal sealed class IndexSummaryRequestConfiguration : IEntityTypeConfiguration<IndexSummaryRequestRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IndexSummaryRequestRow> builder)
    {
        builder.ToTable("IndexSummaryRequests");
        builder.HasKey(x => new { x.WorkspaceId, x.IndexKey, x.DocumentId });
        builder.HasIndex(x => x.RequestId).IsUnique();
        builder.HasOne<IndexDocumentRow>().WithOne().HasForeignKey<IndexSummaryRequestRow>(
            x => new { x.WorkspaceId, x.IndexKey, x.DocumentId }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(x => x.Completed).HasDefaultValue(false);
    }
}


/// <summary>
/// Retains the original result so later summary edits cannot change an upload replay.
/// </summary>
internal sealed record IndexUploadReceiptRow(string UploadId, string WorkspaceId, string IndexKey, string DocumentId,
    string RequestHash, string ReceiptJson);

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
        builder.HasOne<IndexDocumentRow>().WithMany()
            .HasForeignKey(row => new { row.WorkspaceId, row.IndexKey, row.DocumentId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
