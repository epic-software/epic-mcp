using System.Text.Json;
using Epic.Backlog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Backlog.Data.EntityFramework;

/// <summary>
/// One immutable edit and its receipt share a key so a retry never writes a second revision.
/// </summary>
public sealed record BacklogRevision(Guid WorkspaceId, long Sequence, Guid OperationId, string Fingerprint,
    string Actor, DateTimeOffset RecordedAt, string Payload);

/// <summary>
/// The host can map the same ledger as SQLite while owning its provider, transaction and workspace key.
/// </summary>
public static class BacklogLedger
{
    /// <summary>
    /// The sequence is scoped to a workspace. A concurrent insert at the same sequence must conflict.
    /// </summary>
    public static void Configure(ModelBuilder model)
    {
        EntityTypeBuilder<BacklogRevision> row = model.Entity<BacklogRevision>();
        row.ToTable("BacklogRevisions");
        row.HasKey(r => new { r.WorkspaceId, r.Sequence });
        row.HasIndex(r => new { r.WorkspaceId, r.OperationId }).IsUnique();
        row.Property(r => r.Fingerprint).HasMaxLength(64);
        row.Property(r => r.Actor).HasMaxLength(500);
    }

    /// <summary>
    /// Reconstructs current scope in one ordered read while preserving every observation, decision and baseline.
    /// </summary>
    public static Plan Read(DbContext db, Guid workspaceId, CancellationToken cancellationToken)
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
        foreach (BacklogRevision row in db.Set<BacklogRevision>().AsNoTracking().Where(r => r.WorkspaceId == workspaceId).OrderBy(r => r.Sequence))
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
                default: throw new BacklogStorageException("The planning history contains an unreadable change.");
            }
        }

        return new(sequence, [.. milestones.Values], [.. gates.Values], [.. tests.Values], [.. items.Values],
            [.. scenarios.Values], [.. evidence], [.. baselines], [.. decisions]);
    }

    /// <summary>
    /// Stages a single revision under the caller's writer transaction. Replay precedes the version check.
    /// </summary>
    public static PlanReceipt Append(DbContext db, WriteIdentity identity, Func<Plan, Revision> admit, CancellationToken cancellationToken)
    {
        DbSet<BacklogRevision> rows = db.Set<BacklogRevision>();
        BacklogRevision? prior = rows.AsNoTracking().SingleOrDefault(r =>
            r.WorkspaceId == identity.WorkspaceId && r.OperationId == identity.OperationId);
        if (prior is not null)
        {
            return prior.Fingerprint == identity.Fingerprint && prior.Actor == identity.Actor
                ? new(prior.WorkspaceId, prior.OperationId, prior.Sequence)
                : throw new BacklogConflictException("This operation ID was already used for a different edit.");
        }

        Plan plan = Read(db, identity.WorkspaceId, cancellationToken);
        string payload = JsonSerializer.Serialize(admit(plan), JsonSerializerOptions.Web);
        rows.Add(new(identity.WorkspaceId, plan.Revision + 1, identity.OperationId, identity.Fingerprint,
            identity.Actor, identity.RecordedAt, payload));
        return new(identity.WorkspaceId, identity.OperationId, plan.Revision + 1);
    }
}
