using Epic.Reviews.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql.Configurations;

/// <summary>
/// Maps immutable evidence revisions, keyed by repository and revision identity.
/// </summary>
internal sealed class ContentRevisionConfiguration : IEntityTypeConfiguration<ContentRevisionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ContentRevisionRow> builder)
    {
        builder.ToTable("ContentRevisions", table =>
        {
            table.HasCheckConstraint("CK_ContentRevisions_Schema", "EvidenceSchemaVersion > 0");
            table.HasCheckConstraint("CK_ContentRevisions_Digest", "length(DigestSha256) = 64 AND DigestSha256 NOT GLOB '*[^0-9a-f]*'");
        });
        builder.HasKey(row => new { row.RepositoryId, row.RevisionId });
    }
}
