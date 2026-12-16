using Epic.Designer.Data.EntityFramework.RowMappers;
using Epic.Designer.Data.EntityFramework.Rows;
using Epic.Designer.Data.EntityFramework.StoredFormats;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using ScenarioReference = Epic.Designer.Contracts.ScenarioReference;

namespace Epic.Designer.Data.EntityFramework.Sessions;

/// <summary>
/// Serves the processes port inside one operation context.
/// </summary>
/// <param name="db">The operation-owned context.</param>
public sealed partial class DesignerProcessesSession(DbContext db) : IDesignerProcessWriter, IDesignerScenarioCreationWriter
{
    /// <inheritdoc />
    public Task<bool> DomainExistsAsync(Guid workspaceId, string id, CancellationToken cancellationToken) =>
        db.Set<DomainRow>().AnyAsync(row => row.WorkspaceId == workspaceId && row.Id == id, cancellationToken);

    /// <inheritdoc />
    public async Task<Scenario[]> ScenariosAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken)
    {
        ScenarioRow[] rows = await Catalogue(workspaceId, domainId).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(DesignerRows.ToScenario).ToArray();
    }

    /// <inheritdoc />
    public Task<ScenarioReference[]> ScenarioChoicesAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        ScenarioChoiceRows(workspaceId, domainId).ToArrayAsync(cancellationToken);

    /// <summary>
    /// Selects the identities and titles of the scenarios of a domain, in catalogue order.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the domain.</param>
    /// <param name="domainId">The domain of the scenarios.</param>
    /// <returns>The query, for a caller that decides how it runs.</returns>
    internal IQueryable<ScenarioReference> ScenarioChoiceRows(Guid workspaceId, string domainId) =>
        Catalogue(workspaceId, domainId).Select(row => new ScenarioReference(row.Id, row.Title));

    /// <inheritdoc />
    public async Task<Scenario[]> ScenariosInSectionAsync(Guid workspaceId, string domainId, string section, CancellationToken cancellationToken)
    {
        ScenarioRow[] rows = await Catalogue(workspaceId, domainId)
            .Where(row => row.Section == section || (section == "" && row.Section == null))
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(DesignerRows.ToScenario).ToArray();
    }

    /// <inheritdoc />
    public async Task<Scenario?> ScenarioAsync(Guid workspaceId, string domainId, string id, CancellationToken cancellationToken) =>
        await db.Set<ScenarioRow>().FindAsync([workspaceId, domainId, id], cancellationToken).ConfigureAwait(false) is { } row
            ? DesignerRows.ToScenario(row) : null;

    /// <inheritdoc />
    public async Task<ProcessFlow[]> FlowsAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken)
    {
        FlowRow[] rows = await db.Set<FlowRow>()
            .Where(row => row.WorkspaceId == workspaceId && row.DomainId == domainId)
            .OrderBy(row => row.Id).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(DesignerRows.ToFlow).ToArray();
    }

    /// <inheritdoc />
    public async Task<ProcessFlow?> FindFlowAsync(Guid workspaceId, string domainId, Guid id, CancellationToken cancellationToken) =>
        await db.Set<FlowRow>().FindAsync([workspaceId, domainId, id], cancellationToken).ConfigureAwait(false) is { } row
            ? DesignerRows.ToFlow(row) : null;

    /// <inheritdoc />
    public async Task<ProcessFlow[]> ChildFlowsAsync(Guid workspaceId, string domainId, Guid[] parents, CancellationToken cancellationToken)
    {
        FlowRow[] rows = await db.Set<FlowRow>()
            .Where(row => row.WorkspaceId == workspaceId && row.DomainId == domainId && row.ParentFlowId.HasValue
                && parents.Contains(row.ParentFlowId.Value)).OrderBy(row => row.Position).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(DesignerRows.ToFlow).ToArray();
    }

    /// <inheritdoc />
    public Task<bool> UsesRootAsync(Guid workspaceId, string domainId, Guid flowId, CancellationToken cancellationToken) => db.Set<ScenarioRow>()
        .AnyAsync(row => row.WorkspaceId == workspaceId && row.DomainId == domainId && row.ProcessFlowId == flowId, cancellationToken);

    /// <inheritdoc />
    public async Task<ProcessStep[]> StepsAsync(Guid workspaceId, string domainId, Guid[] flows, bool includeRetired,
        CancellationToken cancellationToken)
    {
        StepRow[] rows = await db.Set<StepRow>()
            .Where(row => row.WorkspaceId == workspaceId && row.DomainId == domainId && flows.Contains(row.ProcessFlowId)
                && (includeRetired || row.RetiredAtUtc == null))
            .OrderBy(row => row.Position).ThenBy(row => row.Id).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(DesignerRows.ToStep).ToArray();
    }

    /// <inheritdoc />
    public Task<ProcessStep?> FindStepAsync(Guid workspaceId, Guid stepId, CancellationToken cancellationToken) =>
        DesignerRows.FindStepAsync(db, workspaceId, stepId, cancellationToken);

    /// <inheritdoc />
    public Task SaveAsync(Scenario value, CancellationToken cancellationToken) =>
        DesignerRows.PutAsync(db, Row(value), [value.WorkspaceId, value.DomainId, value.Id], cancellationToken);

    private static ScenarioRow Row(Scenario value) => new()
    {
        WorkspaceId = value.WorkspaceId,
        DomainId = value.DomainId,
        Id = value.Id,
        Title = value.Title,
        Narrative = StoredScenarioNarrative.Write(value.Narrative),
        Section = value.Placement?.Section,
        SectionGroup = value.Placement?.Group,
        SectionOrder = value.Placement?.SectionOrder,
        Position = value.Placement?.Position,
        IsGroupOverview = value.Placement?.IsGroupOverview ?? false,
        ProcessFlowId = value.ProcessFlowId,
        Version = value.Version
    };

    /// <inheritdoc />
    public async Task SavePlacementAsync(Scenario value, CancellationToken cancellationToken)
    {
        ScenarioRow row = await RetainedScenarioAsync(value, cancellationToken).ConfigureAwait(false);
        EntityEntry<ScenarioRow> entry = db.Entry(row);
        ScenarioPlacement placement = value.Placement!;
        if (row.Section is null)
        {
            // A previously unfiled scenario needs a complete unnamed-section placement.
            entry.Property(item => item.Section).CurrentValue = placement.Section;
        }

        entry.Property(item => item.SectionOrder).CurrentValue = placement.SectionOrder;
        entry.Property(item => item.Position).CurrentValue = placement.Position;
        entry.Property(item => item.Version).CurrentValue = value.Version;
    }

    /// <inheritdoc />
    public async Task SaveFlowAssignmentAsync(Scenario value, CancellationToken cancellationToken)
    {
        EntityEntry<ScenarioRow> entry = db.Entry(await RetainedScenarioAsync(value, cancellationToken).ConfigureAwait(false));
        entry.Property(item => item.ProcessFlowId).CurrentValue = value.ProcessFlowId;
        entry.Property(item => item.Version).CurrentValue = value.Version;
    }

    /// <inheritdoc />
    public Task SaveAsync(ProcessFlow value, CancellationToken cancellationToken) =>
        DesignerRows.PutAsync(db, Row(value), [value.WorkspaceId, value.DomainId, value.Id], cancellationToken);

    private static FlowRow Row(ProcessFlow value) => new()
    {
        WorkspaceId = value.WorkspaceId,
        DomainId = value.DomainId,
        Id = value.Id,
        Name = value.Name,
        ParentFlowId = value.ParentFlowId,
        Position = value.Position,
        StructureVersion = value.StructureVersion
    };

    /// <inheritdoc />
    public Task SaveAsync(ProcessStep value, CancellationToken cancellationToken) =>
        DesignerRows.PutAsync(db, Row(value), [value.WorkspaceId, value.Id], cancellationToken);

    private static StepRow Row(ProcessStep value) => new()
    {
        WorkspaceId = value.WorkspaceId,
        DomainId = value.DomainId,
        Id = value.Id,
        ProcessFlowId = value.ProcessFlowId,
        Label = value.Label,
        Description = value.Description,
        Position = value.Position,
        RetiredAtUtc = value.RetiredAtUtc
    };

    private async Task<ScenarioRow> RetainedScenarioAsync(Scenario value, CancellationToken cancellationToken) =>
        await db.Set<ScenarioRow>().FindAsync([value.WorkspaceId, value.DomainId, value.Id], cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("The scenario must exist before its placement or root flow can change.");

    // Sections by their order, the unnamed section and the scenarios without a placement last, then the
    // position inside the section. The title and the ID settle equal positions that were retained earlier.
    private IQueryable<ScenarioRow> Catalogue(Guid workspaceId, string domainId) => db.Set<ScenarioRow>()
        .Where(row => row.WorkspaceId == workspaceId && row.DomainId == domainId)
        .OrderBy(row => row.Section == null || row.Section == "")
        .ThenBy(row => row.SectionOrder ?? ScenarioPlacement.UnfiledSectionOrder).ThenBy(row => row.Section ?? "")
        .ThenBy(row => row.Position ?? 0).ThenBy(row => row.Title).ThenBy(row => row.Id);
}
