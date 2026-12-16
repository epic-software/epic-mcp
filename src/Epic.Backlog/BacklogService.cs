using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Backlog.Domain;
using Epic.Designer.Contracts;
using Epic.Workspace.Contracts;

namespace Epic.Backlog;

/// <summary>
/// A single admitted revision. Only observations and decisions created by the domain can be stored.
/// </summary>
public sealed record Revision(BacklogItem? Item = null, Milestone? Milestone = null, Gate? Gate = null,
    AcceptanceTest? Test = null, ScenarioLink? Scenario = null, Evidence? Evidence = null, Baseline? Baseline = null, Decision? Decision = null,
    string? BacklogName = null, bool CreatesBacklog = false);

/// <summary>
/// Names, selected history and wording must describe the same workspace snapshot.
/// </summary>
public sealed record PlanSnapshot(Plan Plan, BacklogChoice[] Backlogs, PlanningCatalogue Catalogue);

/// <summary>
/// Keeps the original operation and attribution for reconciliation after a lost response.
/// </summary>
public sealed record WriteIdentity(Guid WorkspaceId, Guid OperationId, string Fingerprint, string Actor, DateTimeOffset RecordedAt, Guid BacklogId);

/// <summary>
/// A writer must check replay and evaluate the edit while it holds the workspace revision stable.
/// </summary>
public interface IPlanStore
{
    /// <summary>
    /// Reads the latest plan for the requested workspace only.
    /// </summary>
    Task<PlanSnapshot> ReadAsync(Guid workspaceId, Guid backlogId, CancellationToken cancellationToken);

    /// <summary>
    /// Commits the accepted revision and its operation receipt together.
    /// </summary>
    Task<PlanReceipt> AppendAsync(WriteIdentity identity, ScenarioLink? scenario, Func<PlanSnapshot, Revision> admit, CancellationToken cancellationToken);
}

/// <summary>
/// Runs on the installation that owns the plan. A platform host supplies caller-scoped workspace and catalogue ports.
/// </summary>
public sealed class BacklogService(IPlanStore store, IWorkspaceDirectory workspaces, IRequirementCatalogue requirements,
    TimeProvider clock, Func<string> currentActor, string installation = "connected") : IBacklogOperations
{
    /// <inheritdoc />
    public async Task<BacklogCatalog> CatalogAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkspaceSummary> visible = await workspaces.ListAsync(null, cancellationToken).ConfigureAwait(false);
        return new([.. visible.Select(w => new BacklogWorkspace(w.Id, w.Code, w.Name))]);
    }

    /// <inheritdoc />
    public async Task<BacklogView> ReadAsync(Guid workspaceId, CancellationToken cancellationToken, Guid? backlogId = null)
    {
        await RequireWorkspaceAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        Guid selected = backlogId ?? workspaceId;
        (Plan plan, BacklogChoice[] backlogs, PlanningCatalogue inputs) =
            await store.ReadAsync(workspaceId, selected, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        RequirementDetail[] list = inputs.Requirements;
        var assessment = new Assessment(plan, Wording(list), clock.GetUtcNow());
        ScenarioChoice[] choices = inputs.Domains is null ? [] :
            [.. inputs.Domains.SelectMany(domain => domain.Scenarios.Select(s => new ScenarioChoice(domain.Id, domain.Name, s.Id, s.Title)))];
        return new(workspaceId, Version(workspaceId, selected, plan, list), plan, list, choices,
            assessment.Progress(), assessment.Evaluate(),
            [.. plan.Milestones.Select(m => assessment.Capture(m.Id, "Current scope", currentActor()))], selected, backlogs);
    }

    /// <inheritdoc />
    public async Task<RequirementReceipt> RequirementAsync(Guid workspaceId, RequirementChange requirement, CancellationToken cancellationToken)
    {
        await RequireWorkspaceAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (requirement.OperationId == Guid.Empty)
        {
            throw new PlanningException("Supply an operation ID for the requirement save.");
        }

        RequirementDetail saved = await requirements.SaveRequirementAsync(workspaceId, requirement.Id, requirement.Description,
            requirement.ExpectedVersion, cancellationToken).ConfigureAwait(false);
        return new(workspaceId, requirement.OperationId, requirement.Id, saved);
    }

    /// <inheritdoc />
    public Task<PlanReceipt> SaveAsync(Guid workspaceId, PlanChange change, CancellationToken cancellationToken)
    {
        object?[] fields = [change.Item, change.Milestone, change.Gate, change.Test, change.Scenario, change.Evidence,
            change.Baseline, change.CreateBacklog, change.RenameBacklog];
        if (fields.Count(v => v is not null) != 1)
        {
            throw new PlanningException("Submit exactly one item, milestone, gate, test, scenario link, observation, baseline, backlog creation or rename.");
        }

        return AppendAsync(workspaceId, change.BacklogId ?? workspaceId, change.OperationId, change.ExpectedVersion, change, (snapshot, catalogue, write) =>
        {
            if ((change.CreateBacklog ?? change.RenameBacklog) is { } name)
            {
                bool create = change.CreateBacklog is not null;
                if (create && snapshot.Backlogs.Any(b => b.Id == write.OperationId))
                {
                    throw new BacklogConflictException("Choose a new operation ID for this backlog.");
                }

                return new(BacklogName: BacklogChoice.ValidateName(name, snapshot.Backlogs, create ? null : write.BacklogId),
                    CreatesBacklog: create);
            }

            Plan plan = snapshot.Plan;
            if (change.Scenario is { } scenario)
            {
                string domainId = Planning.Id(scenario.DomainId);
                string scenarioId = Planning.Id(scenario.ScenarioId);
                if (!catalogue.ContainsKey(Planning.Id(scenario.RequirementId)) || snapshot.Catalogue.Domains is not { } domains ||
                    scenario.Linked && !(domains.FirstOrDefault(domain => domain.Id == domainId)
                        ?? throw new DesignerNotFoundException("The domain is unavailable.")).Scenarios.Any(s => s.Id == scenarioId) ||
                    !scenario.Linked && !plan.Scenarios.Contains(scenario with { Linked = true }))
                {
                    throw new PlanningException("Select an available scenario and a requirement of this workspace.");
                }

                return new(Scenario: scenario);
            }

            return change switch
            {
                { Item: { } item } => new(Item: plan.Admit(item, catalogue)),
                { Milestone: { } milestone } => new(Milestone: plan.Admit(milestone)),
                { Gate: { } gate } => new(Gate: plan.Admit(gate, catalogue)),
                { Test: { } test } => new(Test: plan.Admit(test)),
                { Evidence: { } observation } => new(Evidence: plan.Record(observation, catalogue, write.Actor, write.RecordedAt)),
                { Baseline: { } baseline } => new(Baseline: new Assessment(plan, catalogue, write.RecordedAt)
                    .Capture(baseline.MilestoneId, baseline.Name, write.Actor)),
                _ => throw new PlanningException("A change is required.")
            };
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<PlanReceipt> DecideAsync(Guid workspaceId, ReviewDecision decision, CancellationToken cancellationToken) =>
        AppendAsync(workspaceId, decision.BacklogId ?? workspaceId, decision.OperationId, decision.ExpectedVersion, decision, (snapshot, catalogue, write) =>
            new(Decision: new Assessment(snapshot.Plan, catalogue, write.RecordedAt).Decide(decision.MilestoneId, decision.GateId,
                decision.Outcome, decision.Reason, decision.ExpectedScope, write.Actor)), cancellationToken);

    private async Task<PlanReceipt> AppendAsync<T>(Guid workspaceId, Guid backlogId, Guid operationId, string expected, T request,
        Func<PlanSnapshot, IReadOnlyDictionary<string, string>, WriteIdentity, Revision> admit, CancellationToken token)
    {
        await RequireWorkspaceAsync(workspaceId, token).ConfigureAwait(false);
        if (operationId == Guid.Empty || string.IsNullOrWhiteSpace(expected))
        {
            throw new PlanningException("Supply an operation ID and the version returned by the latest read.");
        }

        string fingerprint = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, JsonSerializerOptions.Web)));
        var write = new WriteIdentity(workspaceId, operationId, fingerprint, Planning.Text(currentActor(), "Actor", 500), clock.GetUtcNow(), backlogId);
        return await store.AppendAsync(write, (request as PlanChange)?.Scenario, snapshot =>
        {
            RequirementDetail[] list = snapshot.Catalogue.Requirements;
            if (expected != Version(workspaceId, backlogId, snapshot.Plan, list))
            {
                throw new BacklogConflictException("The plan or requirement wording changed. Refresh and review the current version.");
            }

            return admit(snapshot, Wording(list), write);
        }, token).ConfigureAwait(false);
    }

    private async Task RequireWorkspaceAsync(Guid id, CancellationToken token)
    {
        if (id == Guid.Empty || await workspaces.FindAsync(id, token).ConfigureAwait(false) is null)
        {
            throw new BacklogNotFoundException();
        }
    }

    private static Dictionary<string, string> Wording(RequirementDetail[] list) =>
        list.ToDictionary(r => r.Id, r => r.Description, StringComparer.Ordinal);

    private string Version(Guid workspaceId, Guid backlogId, Plan plan, RequirementDetail[] list)
    {
        StringBuilder input = new StringBuilder(installation).Append('\0').Append(currentActor()).Append('\0')
            .Append(workspaceId.ToString("D")).Append('/').Append(plan.Revision.ToString(CultureInfo.InvariantCulture));
        if (backlogId != workspaceId)
        {
            input.Append('/').Append(backlogId.ToString("D"));
        }

        foreach (RequirementDetail row in list.OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            input.Append('\0').Append(row.Id).Append('\0').Append(row.DescriptionVersion);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input.ToString())));
    }
}
