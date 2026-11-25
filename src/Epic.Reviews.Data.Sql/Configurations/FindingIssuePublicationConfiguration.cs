using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql.Configurations;

/// <summary>
/// Maps the attempts to open an issue, one per operation key, and allows one opened issue per Finding.
/// </summary>
internal sealed class FindingIssuePublicationConfiguration : IEntityTypeConfiguration<FindingIssuePublicationRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FindingIssuePublicationRow> builder)
    {
        builder.ToTable("FindingIssuePublications", table =>
        {
            table.HasCheckConstraint("CK_FindingIssuePublications_Fingerprint", "length(RequestFingerprint) = 32");
            table.HasCheckConstraint("CK_FindingIssuePublications_Status",
                $"Status IN ('{StoredIssueStatus.Uncertain}', '{StoredIssueStatus.Rejected}', '{StoredIssueStatus.Opened}')");
        });
        builder.HasKey(row => row.OperationKey);
        // The stored names are frozen in StoredIssueStatus, not taken from the members of the enum.
        builder.Property(row => row.Status).HasConversion(
            status => StoredIssueStatus.Write(status),
            stored => StoredIssueStatus.Read(stored));
        builder.HasOne<FindingRow>().WithMany()
            .HasForeignKey(row => row.FindingId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.FindingId, row.Status });
        // The last line of defence against a second opened issue for one Finding when two attempts race.
        builder.HasIndex(row => row.FindingId)
            .IsUnique()
            .HasFilter($"Status = '{StoredIssueStatus.Opened}'")
            .HasDatabaseName("IX_FindingIssuePublications_OpenedFinding");
    }
}
