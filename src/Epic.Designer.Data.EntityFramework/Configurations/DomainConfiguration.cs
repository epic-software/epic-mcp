using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps domains and gives workspace-scoped rows a principal that carries the owning workspace.
/// </summary>
internal sealed class DomainConfiguration : IEntityTypeConfiguration<DomainRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DomainRow> builder)
    {
        builder.ToTable("DesignerDomains");
        builder.HasKey(row => row.Id);
        builder.HasAlternateKey(row => new { row.WorkspaceId, row.Id });
        builder.HasIndex(row => new { row.WorkspaceId, row.Name });
        builder.Property(row => row.Version).IsConcurrencyToken();
    }
}
