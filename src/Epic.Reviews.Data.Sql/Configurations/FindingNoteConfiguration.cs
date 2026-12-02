using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql.Configurations;

/// <summary>
/// Maps the notes of a Finding and keeps their authored order.
/// </summary>
internal sealed class FindingNoteConfiguration : IEntityTypeConfiguration<FindingNoteRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FindingNoteRow> builder)
    {
        builder.ToTable("FindingNotes", table => table.HasCheckConstraint("CK_FindingNotes_Ordinal", "Ordinal >= 0"));
        builder.HasKey(row => new { row.FindingId, row.NoteId });
        builder.Property(row => row.CreatedAt).HasConversion<UtcTimestamp>();
        builder.Property(row => row.UpdatedAt).HasConversion<UtcTimestamp>();
        builder.HasIndex(row => new { row.FindingId, row.Ordinal }).IsUnique();
    }
}
