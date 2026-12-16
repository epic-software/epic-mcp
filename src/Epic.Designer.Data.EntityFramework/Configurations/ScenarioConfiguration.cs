using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps scenarios, keeps the domain and the root flow inside the workspace of the scenario, and keeps one
/// overview per group.
/// </summary>
/// <remarks>
/// The check that keeps a placement complete is written in the SQL of a database, so each storage adds its own.
/// </remarks>
internal sealed class ScenarioConfiguration : IEntityTypeConfiguration<ScenarioRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ScenarioRow> builder)
    {
        builder.ToTable("DesignerScenarios");
        builder.HasKey(row => new { row.WorkspaceId, row.DomainId, row.Id });
        // Serves the catalogue order and the read of one section.
        builder.HasIndex(row => new { row.WorkspaceId, row.DomainId, row.Section, row.Position });
        builder.HasIndex(row => new { row.WorkspaceId, row.DomainId, row.Section, row.SectionGroup })
            .IsUnique().HasFilter("\"IsGroupOverview\" = 1");
        builder.Property(row => row.Version).IsConcurrencyToken();
        builder.HasOne<DomainRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.DomainId })
            .HasPrincipalKey(row => new { row.WorkspaceId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FlowRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.DomainId, row.ProcessFlowId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
