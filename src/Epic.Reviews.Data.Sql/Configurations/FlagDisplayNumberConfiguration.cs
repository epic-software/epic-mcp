using Epic.Reviews.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql.Configurations;

/// <summary>
/// Maps the database-assigned display numbers of Flags.
/// </summary>
internal sealed class FlagDisplayNumberConfiguration : IEntityTypeConfiguration<FlagDisplayNumberRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FlagDisplayNumberRow> builder)
    {
        builder.ToTable("FlagDisplayNumbers");
        builder.HasKey(row => row.Number);
        builder.HasOne<FlagRow>().WithOne(flag => flag.DisplayNumber)
            .HasForeignKey<FlagDisplayNumberRow>(row => row.FlagId);
    }
}
