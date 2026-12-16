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
    public Requirement[] Requirements(Guid workspaceId, string[]? ids = null)
    {
        IQueryable<RequirementRow> rows = db.Set<RequirementRow>().Where(row => row.WorkspaceId == workspaceId);
        if (ids is not null)
        {
            rows = rows.Where(row => ids.Contains(row.Id));
        }

        return rows.OrderBy(row => row.Id).ToArray().Select(DesignerRows.ToRequirement).ToArray();
    }

    /// <inheritdoc />
    public Requirement? Requirement(Guid workspaceId, string id) =>
        db.Set<RequirementRow>().Find(workspaceId, id) is { } row ? DesignerRows.ToRequirement(row) : null;

    /// <inheritdoc />
    public StepRequirement[] Links(Guid workspaceId, Guid[] steps) => db.Set<StepRequirementRow>()
        .Where(row => row.WorkspaceId == workspaceId && steps.Contains(row.StepId)).ToArray().Select(DesignerRows.ToLink).ToArray();

    /// <inheritdoc />
    public StepRequirement? Link(Guid workspaceId, Guid stepId, string requirementId) =>
        db.Set<StepRequirementRow>().Find(workspaceId, stepId, requirementId) is { } row ? DesignerRows.ToLink(row) : null;

    /// <inheritdoc />
    public void Save(Guid workspaceId, Requirement value) => DesignerRows.Put(db, new RequirementRow
    {
        WorkspaceId = workspaceId,
        Id = value.Id,
        Description = value.Description
    }, workspaceId, value.Id);

    /// <inheritdoc />
    public void Save(StepRequirement value) => DesignerRows.Put(db, Row(value), value.WorkspaceId, value.StepId, value.RequirementId);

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

    /// <inheritdoc />
    public ProcessStep[] StepsForRequirement(Guid workspaceId, string requirementId)
    {
        IQueryable<StepRow> steps =
            from link in db.Set<StepRequirementRow>()
            join step in db.Set<StepRow>() on new { link.WorkspaceId, Id = link.StepId } equals new { step.WorkspaceId, step.Id }
            where link.WorkspaceId == workspaceId && link.RequirementId == requirementId && link.UnlinkedAtUtc == null
                && step.RetiredAtUtc == null
            orderby step.DomainId, step.ProcessFlowId, step.Position, step.Id
            select step;
        return steps.ToArray().Select(DesignerRows.ToStep).ToArray();
    }

    /// <inheritdoc />
    public ProcessStep? FindStep(Guid workspaceId, Guid stepId) =>
        DesignerRows.FindStep(db, workspaceId, stepId);
}
