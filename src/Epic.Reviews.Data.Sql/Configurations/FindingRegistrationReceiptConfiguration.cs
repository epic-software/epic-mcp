using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql.Configurations;

/// <summary>
/// Maps registration receipts, one per operation key and one per Finding.
/// </summary>
internal sealed class FindingRegistrationReceiptConfiguration : IEntityTypeConfiguration<FindingRegistrationReceiptRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FindingRegistrationReceiptRow> builder)
    {
        builder.ToTable("FindingRegistrationReceipts", table =>
            table.HasCheckConstraint("CK_FindingRegistrationReceipts_Fingerprint", "length(RequestFingerprint) = 32"));
        builder.HasKey(row => row.OperationKey);
        builder.Property(row => row.CommittedUtc).HasConversion<UtcTimestamp>();
        builder.HasOne<FindingRow>().WithOne()
            .HasForeignKey<FindingRegistrationReceiptRow>(row => row.FindingId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
