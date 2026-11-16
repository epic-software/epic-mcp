using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql.Configurations;

/// <summary>
/// Maps comment publication attempts, one per operation key.
/// </summary>
internal sealed class FindingCommentPublicationConfiguration : IEntityTypeConfiguration<FindingCommentPublicationRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FindingCommentPublicationRow> builder)
    {
        builder.ToTable("FindingCommentPublications", table =>
        {
            table.HasCheckConstraint("CK_FindingCommentPublications_Fingerprint", "length(RequestFingerprint) = 32");
            table.HasCheckConstraint("CK_FindingCommentPublications_Status",
                $"Status IN ('{StoredCommentStatus.Uncertain}', '{StoredCommentStatus.Rejected}', '{StoredCommentStatus.Posted}')");
        });
        builder.HasKey(row => row.OperationKey);
        // The stored names are frozen in StoredCommentStatus, not taken from the members of the enum.
        builder.Property(row => row.Status).HasConversion(
            status => StoredCommentStatus.Write(status),
            stored => StoredCommentStatus.Read(stored));
        builder.HasOne<FindingRow>().WithMany()
            .HasForeignKey(row => row.FindingId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.FindingId, row.Status });
    }
}
