using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Retains external identities separately from workspace repository membership.
/// </summary>
/// <param name="OrganizationId">The binding's installation scope.</param>
/// <param name="Authority">The provider and account namespace.</param>
/// <param name="Scope">Thread or project.</param>
/// <param name="ExternalId">The ordinal external identity.</param>
/// <param name="WorkspaceId">The existing workspace destination.</param>
internal sealed record WorkspaceContextBindingRow(string OrganizationId, string Authority, string Scope, string ExternalId, string WorkspaceId);

/// <summary>
/// Gives concurrent link requests one binding per external context.
/// </summary>
internal sealed class WorkspaceContextConfiguration : IEntityTypeConfiguration<WorkspaceContextBindingRow>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<WorkspaceContextBindingRow> builder)
    {
        builder.ToTable("WorkspaceContextBindings", table =>
        {
            table.HasCheckConstraint("CK_WorkspaceContextBindings_Scope", "Scope IN ('thread', 'project')");
            table.HasCheckConstraint("CK_WorkspaceContextBindings_Authority", "length(Authority) BETWEEN 1 AND 256");
            table.HasCheckConstraint("CK_WorkspaceContextBindings_ExternalId", "length(ExternalId) BETWEEN 1 AND 512");
        });
        builder.HasKey(row => new { row.OrganizationId, row.Authority, row.Scope, row.ExternalId });
        builder.HasOne<WorkspaceRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.OrganizationId })
            .HasPrincipalKey(row => new { row.WorkspaceId, row.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}
