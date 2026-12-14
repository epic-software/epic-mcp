using Epic.Designer.Data.Sql.Rows;
using Epic.Designer.Data.Sql.StoredFormats;
using Epic.Designer.Domain;

namespace Epic.Designer.Data.Sql;

internal sealed partial class DesignerProcessesSession
{
    private DesignerRequirementsSession? _creationRequirements;

    private DesignerRequirementsSession CreationRequirements => _creationRequirements ??= new(db);

    /// <inheritdoc />
    public Requirement? Requirement(Guid workspaceId, string id) => CreationRequirements.Requirement(workspaceId, id);

    /// <inheritdoc />
    public void Insert(Scenario scenario, IEnumerable<ProcessFlow> flows, IEnumerable<ProcessStep> steps, IEnumerable<StepRequirement> links)
    {
        db.Set<ScenarioRow>().Add(Row(scenario));
        db.Set<FlowRow>().AddRange(flows.Select(Row));
        db.Set<StepRow>().AddRange(steps.Select(Row));
        db.Set<StepRequirementRow>().AddRange(links.Select(DesignerRequirementsSession.Row));
    }

    /// <inheritdoc />
    public ScenarioCreationReplay? FindCreation(Guid workspaceId, string domainId, Guid idempotencyKey)
    {
        ScenarioCreationRow? row = db.Set<ScenarioCreationRow>().Find(workspaceId, domainId, idempotencyKey);
        return row is null ? null : new(row.Fingerprint, StoredScenarioCreationReceipt.Read(row.Receipt));
    }

    /// <inheritdoc />
    public void RecordCreation(Guid workspaceId, string domainId, Guid idempotencyKey, ScenarioCreationReplay replay) =>
        db.Set<ScenarioCreationRow>().Add(new ScenarioCreationRow
        {
            WorkspaceId = workspaceId,
            DomainId = domainId,
            IdempotencyKey = idempotencyKey,
            ScenarioId = replay.Receipt.Scenario.Id,
            Fingerprint = replay.Fingerprint,
            Receipt = StoredScenarioCreationReceipt.Write(replay.Receipt)
        });
}
