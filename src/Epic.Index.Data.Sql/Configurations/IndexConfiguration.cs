using Epic.Index.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.Sql.Configurations;

/// <summary>
/// Scopes each index key to its owning workspace.
/// </summary>
internal sealed class IndexConfiguration : IEntityTypeConfiguration<IndexRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IndexRow> builder)
    {
        builder.ToTable("Indexes");
        builder.HasKey(row => new { row.WorkspaceId, row.IndexKey });
    }
}
