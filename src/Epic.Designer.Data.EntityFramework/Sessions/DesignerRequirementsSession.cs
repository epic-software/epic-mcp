using Epic.Designer.Data.EntityFramework.RowMappers;
using Epic.Designer.Data.EntityFramework.Rows;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.EntityFramework.Sessions;

/// <summary>
/// Serves the requirements port inside one operation context.
/// </summary>
/// <param name="db">The operation-owned context.</param>
public sealed class DesignerRequirementsSession(DbContext db) : IDesignerRequirementWriter
{
    /// <inheritdoc />
    public async Task<Requirement[]> RequirementsAsync(Guid workspaceId, string[]? ids, CancellationToken cancellationToken)
    {
        RequirementRow[] rows = await RequirementRows(workspaceId, ids).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(DesignerRows.ToRequirement).ToArray();
    }

    /// <summary>
    /// Selects the requirements of a workspace by their ID, or only the given ones.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the requirements.</param>
    /// <param name="ids">The requirements to select, or null for all of them.</param>
    /// <returns>The query, for a caller that decides how it runs.</returns>
    internal IQueryable<RequirementRow> RequirementRows(Guid workspaceId, string[]? ids)
    {
        IQueryable<RequirementRow> rows = db.Set<RequirementRow>().Where(row => row.WorkspaceId == workspaceId);
        if (ids is not null)
        {
            rows = rows.Where(row => ids.Contains(row.Id));
        }

        return rows.OrderBy(row => row.Id);
    }

    /// <inheritdoc />
    public async Task<Requirement?> RequirementAsync(Guid workspaceId, string id, CancellationToken cancellationToken) =>
        await db.Set<RequirementRow>().FindAsync([workspaceId, id], cancellationToken).ConfigureAwait(false) is { } row
            ? DesignerRows.ToRequirement(row) : null;

    /// <summary>
    /// Reads retained links for the selected steps.
    /// </summary>
    /// <param name="workspaceId">The workspace of the steps.</param>
    /// <param name="steps">The steps whose links are read.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>The links of the steps, the unlinked ones included.</returns>
    public async Task<StepRequirement[]> LinksAsync(Guid workspaceId, Guid[] steps, CancellationToken cancellationToken)
    {
        StepRequirementRow[] rows = await db.Set<StepRequirementRow>()
            .Where(row => row.WorkspaceId == workspaceId && steps.Contains(row.StepId)).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(DesignerRows.ToLink).ToArray();
    }

    /// <inheritdoc />
    public async Task<StepRequirement?> LinkAsync(Guid workspaceId, Guid stepId, string requirementId, CancellationToken cancellationToken) =>
        await db.Set<StepRequirementRow>().FindAsync([workspaceId, stepId, requirementId], cancellationToken).ConfigureAwait(false) is { } row
            ? DesignerRows.ToLink(row) : null;

    /// <inheritdoc />
    public Task SaveAsync(Guid workspaceId, Requirement value, CancellationToken cancellationToken) => DesignerRows.PutAsync(db, new RequirementRow
    {
        WorkspaceId = workspaceId,
        Id = value.Id,
        Description = value.Description
    }, [workspaceId, value.Id], cancellationToken);

    /// <inheritdoc />
    public Task SaveAsync(StepRequirement value, CancellationToken cancellationToken) =>
        DesignerRows.PutAsync(db, Row(value), [value.WorkspaceId, value.StepId, value.RequirementId], cancellationToken);

    /// <summary>
    /// Shares the link layout between insert-only creation and later edits.
    /// </summary>
    internal static StepRequirementRow Row(StepRequirement value) => new()
    {
        WorkspaceId = value.WorkspaceId,
        StepId = value.StepId,
        RequirementId = value.RequirementId,
        UnlinkedAtUtc = value.UnlinkedAtUtc
    };

    /// <summary>
    /// Finds active steps across the workspace that adopt this requirement.
    /// </summary>
    /// <param name="workspaceId">The workspace of the requirement.</param>
    /// <param name="requirementId">The requirement whose uses are read.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>The steps by domain, flow, position and ID.</returns>
    public async Task<ProcessStep[]> StepsForRequirementAsync(Guid workspaceId, string requirementId, CancellationToken cancellationToken)
    {
        IQueryable<StepRow> steps =
            from link in db.Set<StepRequirementRow>()
            join step in db.Set<StepRow>() on new { link.WorkspaceId, Id = link.StepId } equals new { step.WorkspaceId, step.Id }
            where link.WorkspaceId == workspaceId && link.RequirementId == requirementId && link.UnlinkedAtUtc == null
                && step.RetiredAtUtc == null
            orderby step.DomainId, step.ProcessFlowId, step.Position, step.Id
            select step;
        StepRow[] rows = await steps.ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(DesignerRows.ToStep).ToArray();
    }

    /// <inheritdoc />
    public Task<ProcessStep?> FindStepAsync(Guid workspaceId, Guid stepId, CancellationToken cancellationToken) =>
        DesignerRows.FindStepAsync(db, workspaceId, stepId, cancellationToken);
}
