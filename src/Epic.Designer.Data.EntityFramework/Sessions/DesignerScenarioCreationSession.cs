using Epic.Designer.Data.EntityFramework.Rows;
using Epic.Designer.Data.EntityFramework.StoredFormats;
using Epic.Designer.Domain;

namespace Epic.Designer.Data.EntityFramework.Sessions;

public sealed partial class DesignerProcessesSession
{
    private DesignerRequirementsSession? _creationRequirements;

    private DesignerRequirementsSession CreationRequirements => _creationRequirements ??= new(db);

    /// <inheritdoc />
    public Task<Requirement?> RequirementAsync(Guid workspaceId, string id, CancellationToken cancellationToken) =>
        CreationRequirements.RequirementAsync(workspaceId, id, cancellationToken);

    /// <inheritdoc />
    public void Insert(Scenario scenario, IEnumerable<ProcessFlow> flows, IEnumerable<ProcessStep> steps, IEnumerable<StepRequirement> links)
    {
        db.Set<ScenarioRow>().Add(Row(scenario));
        db.Set<FlowRow>().AddRange(flows.Select(Row));
        db.Set<StepRow>().AddRange(steps.Select(Row));
        db.Set<StepRequirementRow>().AddRange(links.Select(DesignerRequirementsSession.Row));
    }

    /// <inheritdoc />
    public async Task<ScenarioCreationReplay?> FindCreationAsync(Guid workspaceId, string domainId, Guid idempotencyKey,
        CancellationToken cancellationToken)
    {
        ScenarioCreationRow? row = await db.Set<ScenarioCreationRow>().FindAsync([workspaceId, domainId, idempotencyKey], cancellationToken)
            .ConfigureAwait(false);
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
