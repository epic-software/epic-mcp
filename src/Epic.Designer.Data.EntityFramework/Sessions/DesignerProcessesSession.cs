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
    public bool DomainExists(Guid workspaceId, string id) =>
        db.Set<DomainRow>().Any(row => row.WorkspaceId == workspaceId && row.Id == id);

    /// <inheritdoc />
    public Scenario[] Scenarios(Guid workspaceId, string domainId) =>
        Catalogue(workspaceId, domainId).ToArray().Select(DesignerRows.ToScenario).ToArray();

    /// <inheritdoc />
    public ScenarioReference[] ScenarioChoices(Guid workspaceId, string domainId) =>
        Catalogue(workspaceId, domainId).Select(row => new ScenarioReference(row.Id, row.Title)).ToArray();

    /// <inheritdoc />
    public Scenario[] ScenariosInSection(Guid workspaceId, string domainId, string section) => Catalogue(workspaceId, domainId)
        .Where(row => row.Section == section || (section == "" && row.Section == null))
        .ToArray().Select(DesignerRows.ToScenario).ToArray();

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
        DesignerRows.FindStep(db, workspaceId, stepId);

    /// <inheritdoc />
    public void Save(Scenario value) => DesignerRows.Put(db, Row(value), value.WorkspaceId, value.DomainId, value.Id);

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
    public void SavePlacement(Scenario value)
    {
        ScenarioRow row = RetainedScenario(value);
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
    public void SaveFlowAssignment(Scenario value)
    {
        EntityEntry<ScenarioRow> entry = db.Entry(RetainedScenario(value));
        entry.Property(item => item.ProcessFlowId).CurrentValue = value.ProcessFlowId;
        entry.Property(item => item.Version).CurrentValue = value.Version;
    }

    /// <inheritdoc />
    public void Save(ProcessFlow value) => DesignerRows.Put(db, Row(value), value.WorkspaceId, value.DomainId, value.Id);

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
    public void Save(ProcessStep value) => DesignerRows.Put(db, Row(value), value.WorkspaceId, value.Id);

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

    private ScenarioRow RetainedScenario(Scenario value) =>
        db.Set<ScenarioRow>().Find(value.WorkspaceId, value.DomainId, value.Id)
        ?? throw new InvalidOperationException("The scenario must exist before its placement or root flow can change.");

    // Sections by their order, the unnamed section and the scenarios without a placement last, then the
    // position inside the section. The title and the ID settle equal positions that were retained earlier.
    private IQueryable<ScenarioRow> Catalogue(Guid workspaceId, string domainId) => db.Set<ScenarioRow>()
        .Where(row => row.WorkspaceId == workspaceId && row.DomainId == domainId)
        .OrderBy(row => row.Section == null || row.Section == "")
        .ThenBy(row => row.SectionOrder ?? ScenarioPlacement.UnfiledSectionOrder).ThenBy(row => row.Section ?? "")
        .ThenBy(row => row.Position ?? 0).ThenBy(row => row.Title).ThenBy(row => row.Id);
}
