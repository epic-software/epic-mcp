using Epic.Designer.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.Sql.Configurations;

/// <summary>
/// Maps scenarios, keeps the domain and the root flow inside the workspace of the scenario, and keeps a
/// placement complete and one overview per group.
/// </summary>
internal sealed class ScenarioConfiguration : IEntityTypeConfiguration<ScenarioRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ScenarioRow> builder)
    {
        builder.ToTable("DesignerScenarios", table => table.HasCheckConstraint("CK_DesignerScenarios_Placement",
            "((Section IS NULL AND SectionGroup IS NULL AND SectionOrder IS NULL AND Position IS NULL AND IsGroupOverview = 0) " +
            "OR (Section IS NOT NULL AND SectionOrder IS NOT NULL AND SectionOrder >= 0 AND Position IS NOT NULL AND Position >= 0)) " +
            "AND IsGroupOverview IN (0, 1) AND (IsGroupOverview = 0 OR (" +
            "Section IS NOT NULL AND trim(Section, char(9,10,11,12,13,32,133,160,5760,8192,8193,8194,8195,8196,8197,8198,8199,8200,8201,8202,8232,8233,8239,8287,12288)) <> '' " +
            "AND SectionGroup IS NOT NULL AND trim(SectionGroup, char(9,10,11,12,13,32,133,160,5760,8192,8193,8194,8195,8196,8197,8198,8199,8200,8201,8202,8232,8233,8239,8287,12288)) <> ''))"));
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
