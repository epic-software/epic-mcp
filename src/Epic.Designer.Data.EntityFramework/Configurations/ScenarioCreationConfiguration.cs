using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Scopes scenario creation receipts to the owning catalogue and scenario.
/// </summary>
internal sealed class ScenarioCreationConfiguration : IEntityTypeConfiguration<ScenarioCreationRow>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<ScenarioCreationRow> builder)
    {
        builder.ToTable("DesignerScenarioCreations");
        builder.HasKey(row => new { row.WorkspaceId, row.DomainId, row.IdempotencyKey });
        builder.HasOne<ScenarioRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.DomainId, row.ScenarioId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
