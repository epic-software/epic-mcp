using Epic.Designer.Data.Sql.Rows;
using Epic.Designer.Data.Sql.StoredFormats;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Serves the processes port inside one operation context.
/// </summary>
internal sealed class DesignerProcessesSession(DesignerDbContext db) : IDesignerProcessWriter
{
    /// <inheritdoc />
    public bool DomainExists(Guid workspaceId, string id) =>
        db.Set<DomainRow>().Any(row => row.WorkspaceId == workspaceId && row.Id == id);

    /// <inheritdoc />
    public Scenario[] Scenarios(Guid workspaceId, string domainId) => InCatalogueOrder(db.Set<ScenarioRow>()
        .Where(row => row.WorkspaceId == workspaceId && row.DomainId == domainId));

    /// <inheritdoc />
    public Scenario[] ScenariosInSection(Guid workspaceId, string domainId, string section) => InCatalogueOrder(db.Set<ScenarioRow>()
        .Where(row => row.WorkspaceId == workspaceId && row.DomainId == domainId
            && (row.Section == section || (section == "" && row.Section == null))));

    /// <inheritdoc />
    public Scenario? Scenario(Guid workspaceId, string domainId, string id) =>
        db.Set<ScenarioRow>().Find(workspaceId, domainId, id) is { } row ? DesignerRows.ToScenario(row) : null;

    /// <inheritdoc />
    public ProcessFlow[] Flows(Guid workspaceId, string domainId) => db.Set<FlowRow>()
        .Where(row => row.WorkspaceId == workspaceId && row.DomainId == domainId).ToArray()
        .Select(DesignerRows.ToFlow).ToArray();

    /// <inheritdoc />
    public ProcessFlow? FindFlow(Guid workspaceId, string domainId, Guid id) =>
        db.Set<FlowRow>().Find(workspaceId, domainId, id) is { } row ? DesignerRows.ToFlow(row) : null;

    /// <inheritdoc />
    public ProcessFlow[] ChildFlows(Guid workspaceId, string domainId, Guid[] parents) => db.Set<FlowRow>()
        .Where(row => row.WorkspaceId == workspaceId && row.DomainId == domainId && row.ParentFlowId.HasValue
            && parents.Contains(row.ParentFlowId.Value)).OrderBy(row => row.Position).ToArray().Select(DesignerRows.ToFlow).ToArray();

    /// <inheritdoc />
    public bool UsesRoot(Guid workspaceId, string domainId, Guid flowId) => db.Set<ScenarioRow>()
        .Any(row => row.WorkspaceId == workspaceId && row.DomainId == domainId && row.ProcessFlowId == flowId);

    /// <inheritdoc />
    public ProcessStep[] Steps(Guid workspaceId, string domainId, Guid[] flows, bool includeRetired) => db.Set<StepRow>()
        .Where(row => row.WorkspaceId == workspaceId && row.DomainId == domainId && flows.Contains(row.ProcessFlowId)
            && (includeRetired || row.RetiredAtUtc == null))
        .OrderBy(row => row.Position).ThenBy(row => row.Id).ToArray().Select(DesignerRows.ToStep).ToArray();

    /// <inheritdoc />
    public ProcessStep? FindStep(Guid workspaceId, Guid stepId) =>
        db.Set<StepRow>().Find(workspaceId, stepId) is { } row ? DesignerRows.ToStep(row) : null;

    /// <inheritdoc />
    public void Save(Scenario value) => DesignerRows.Put(db, new ScenarioRow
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
    }, value.WorkspaceId, value.DomainId, value.Id);

    /// <inheritdoc />
    public void Save(ProcessFlow value) => DesignerRows.Put(db, new FlowRow
    {
        WorkspaceId = value.WorkspaceId,
        DomainId = value.DomainId,
        Id = value.Id,
        Name = value.Name,
        ParentFlowId = value.ParentFlowId,
        Position = value.Position,
        StructureVersion = value.StructureVersion
    }, value.WorkspaceId, value.DomainId, value.Id);

    /// <inheritdoc />
    public void Save(ProcessStep value) => DesignerRows.Put(db, new StepRow
    {
        WorkspaceId = value.WorkspaceId,
        DomainId = value.DomainId,
        Id = value.Id,
        ProcessFlowId = value.ProcessFlowId,
        Label = value.Label,
        Description = value.Description,
        Position = value.Position,
        RetiredAtUtc = value.RetiredAtUtc
    }, value.WorkspaceId, value.Id);

    // Sections by their order, the unnamed section and the scenarios without a placement last, then the
    // position inside the section. The title and the ID settle equal positions that were retained earlier.
    private static Scenario[] InCatalogueOrder(IQueryable<ScenarioRow> rows) => rows
        .OrderBy(row => row.SectionOrder ?? ScenarioPlacement.UnfiledSectionOrder).ThenBy(row => row.Section ?? "")
        .ThenBy(row => row.Position ?? 0).ThenBy(row => row.Title).ThenBy(row => row.Id)
        .ToArray().Select(DesignerRows.ToScenario).ToArray();
}
