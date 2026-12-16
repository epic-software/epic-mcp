using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps Git repository sources and keeps one source per provider repository in a workspace.
/// </summary>
internal sealed class GitSourceConfiguration : IEntityTypeConfiguration<GitSourceRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<GitSourceRow> builder)
    {
        builder.ToTable("DesignerGitRepositorySources");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.HasAlternateKey(row => new { row.WorkspaceId, row.Id });
        builder.HasIndex(row => new { row.WorkspaceId, row.ProviderConnectionId, row.Provider, row.NativeRepositoryId }).IsUnique();
    }
}
