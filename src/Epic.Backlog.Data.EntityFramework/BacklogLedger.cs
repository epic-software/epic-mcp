using System.Text.Json;
using Epic.Backlog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Backlog.Data.EntityFramework;

/// <summary>
/// One immutable edit and its receipt share a key so a retry never writes a second revision.
/// </summary>
public sealed record BacklogRevision(Guid WorkspaceId, long Sequence, Guid OperationId, string Fingerprint,
    string Actor, DateTimeOffset RecordedAt, string Payload, Guid BacklogId, string? BacklogName);

/// <summary>
/// The host can map the same ledger as SQLite while owning its provider, transaction and workspace key.
/// </summary>
public static class BacklogLedger
{
    /// <summary>
    /// The sequence is scoped to one backlog. A concurrent insert at the same sequence must conflict.
    /// </summary>
    public static void Configure(ModelBuilder model)
    {
        EntityTypeBuilder<BacklogRevision> row = model.Entity<BacklogRevision>();
        row.ToTable("BacklogRevisions");
        row.HasKey(r => new { r.WorkspaceId, r.BacklogId, r.Sequence });
        row.Property(r => r.BacklogName).HasMaxLength(100);
        row.HasIndex(r => new { r.WorkspaceId, r.OperationId }).IsUnique();
        row.Property(r => r.Fingerprint).HasMaxLength(64);
        row.Property(r => r.Actor).HasMaxLength(500);
    }

    /// <summary>
    /// Reconstructs current scope in one ordered read while preserving every observation, decision and baseline.
    /// </summary>
    public static PlanSnapshot Read(DbContext db, Guid workspaceId, Guid backlogId, CancellationToken cancellationToken)
    {
        IQueryable<BacklogRevision> workspace = db.Set<BacklogRevision>().AsNoTracking().Where(r => r.WorkspaceId == workspaceId);
        // The original plan exists even before its first edit. Only naming revisions are needed for the picker.
        Dictionary<Guid, string> names = new() { [workspaceId] = "Main" };
        foreach (var row in workspace.Where(r => r.BacklogName != null).OrderBy(r => r.Sequence)
            .Select(r => new { r.BacklogId, r.BacklogName }))
        {
            cancellationToken.ThrowIfCancellationRequested();
            names[row.BacklogId] = row.BacklogName!;
        }

        if (!names.ContainsKey(backlogId))
        {
            throw new BacklogNotFoundException();
        }

        BacklogChoice[] choices = [.. names.Select(n => new BacklogChoice(n.Key, n.Value))
            .OrderByDescending(b => b.Id == workspaceId).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase)];
        return new(Replay(workspace.Where(r => r.BacklogId == backlogId).OrderBy(r => r.Sequence), cancellationToken), choices);
    }

    private static Plan Replay(IEnumerable<BacklogRevision> history, CancellationToken cancellationToken)
    {
        Dictionary<string, Milestone> milestones = [];
        Dictionary<string, Gate> gates = [];
        Dictionary<string, AcceptanceTest> tests = [];
        Dictionary<string, BacklogItem> items = [];
        Dictionary<(string Requirement, string Domain, string Scenario), ScenarioLink> scenarios = [];
        List<Evidence> evidence = [];
        List<Baseline> baselines = [];
        List<Decision> decisions = [];
        long sequence = 0;
        foreach (BacklogRevision row in history)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++sequence != row.Sequence)
            {
                throw new BacklogStorageException("The planning history has a gap.");
            }

            switch (JsonSerializer.Deserialize<Revision>(row.Payload, JsonSerializerOptions.Web))
            {
                case { Milestone: { } milestone }: milestones[milestone.Id] = milestone; break;
                case { Gate: { } gate }: gates[gate.Id] = gate; break;
                case { Test: { } test }: tests[test.Id] = test; break;
                case { Item: { } item }: items[item.Id] = item; break;
                case { Scenario: { } link }:
                    (string, string, string) key = (link.RequirementId, link.DomainId, link.ScenarioId);
                    if (link.Linked)
                    {
                        scenarios[key] = link;
                    }
                    else
                    {
                        scenarios.Remove(key);
                    }

                    break;
                case { Evidence: { } record }: evidence.Add(record); break;
                case { Baseline: { } baseline }: baselines.Add(baseline); break;
                case { Decision: { } decision }: decisions.Add(decision); break;
                case { BacklogName: { } name } when row.BacklogName == name: break;
                default: throw new BacklogStorageException("The planning history contains an unreadable change.");
            }
        }

        return new(sequence, [.. milestones.Values], [.. gates.Values], [.. tests.Values], [.. items.Values],
            [.. scenarios.Values], [.. evidence], [.. baselines], [.. decisions]);
    }

    /// <summary>
    /// Stages a single revision under the caller's writer transaction. Replay precedes the version check.
    /// </summary>
    public static PlanReceipt Append(DbContext db, WriteIdentity identity, Func<PlanSnapshot, Revision> admit, CancellationToken cancellationToken)
    {
        DbSet<BacklogRevision> rows = db.Set<BacklogRevision>();
        BacklogRevision? prior = rows.AsNoTracking().SingleOrDefault(r =>
            r.WorkspaceId == identity.WorkspaceId && r.OperationId == identity.OperationId);
        if (prior is not null)
        {
            return prior.Fingerprint == identity.Fingerprint && prior.Actor == identity.Actor
                ? new(prior.WorkspaceId, prior.OperationId, prior.Sequence, prior.BacklogId)
                : throw new BacklogConflictException("This operation ID was already used for a different edit.");
        }

        PlanSnapshot snapshot = Read(db, identity.WorkspaceId, identity.BacklogId, cancellationToken);
        Revision edit = admit(snapshot);
        Guid destination = edit.CreatesBacklog ? identity.OperationId : identity.BacklogId;
        long sequence = edit.CreatesBacklog ? 1 : snapshot.Plan.Revision + 1;
        string payload = JsonSerializer.Serialize(edit, JsonSerializerOptions.Web);
        rows.Add(new(identity.WorkspaceId, sequence, identity.OperationId, identity.Fingerprint,
            identity.Actor, identity.RecordedAt, payload, destination, edit.BacklogName));
        return new(identity.WorkspaceId, identity.OperationId, sequence, destination);
    }
}
