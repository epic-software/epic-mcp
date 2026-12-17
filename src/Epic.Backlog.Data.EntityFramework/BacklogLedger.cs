using System.Text.Json;
using Epic.Backlog.Domain;
using Epic.Designer.Contracts;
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
    /// An append stages a snapshot once this many revisions follow the latest one, so a read replays fewer revisions than this.
    /// </summary>
    private const int RevisionsPerSnapshot = 50;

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

        EntityTypeBuilder<BacklogSnapshot> snapshot = model.Entity<BacklogSnapshot>();
        snapshot.ToTable("BacklogSnapshots");
        snapshot.HasKey(s => new { s.WorkspaceId, s.BacklogId, s.Sequence });
    }

    /// <summary>
    /// Reconstructs current scope in one ordered read while preserving every observation, decision and baseline.
    /// </summary>
    public static async Task<PlanSnapshot> ReadAsync(DbContext db, Guid workspaceId, Guid backlogId,
        Func<CancellationToken, Task<PlanningCatalogue>> catalogue, CancellationToken cancellationToken) =>
        (await LoadAsync(db, workspaceId, backlogId, catalogue, cancellationToken).ConfigureAwait(false)).Snapshot;

    private sealed record Loaded(PlanSnapshot Snapshot, PlanReplay Replay, long SnapshotSequence);

    private static async Task<Loaded> LoadAsync(DbContext db, Guid workspaceId, Guid backlogId,
        Func<CancellationToken, Task<PlanningCatalogue>> catalogue, CancellationToken cancellationToken)
    {
        IQueryable<BacklogRevision> workspace = db.Set<BacklogRevision>().AsNoTracking().Where(r => r.WorkspaceId == workspaceId);
        // The original plan exists even before its first edit. Only naming revisions are needed for the picker.
        Dictionary<Guid, string> names = new() { [workspaceId] = "Main" };
        foreach (var row in await workspace.Where(r => r.BacklogName != null).OrderBy(r => r.Sequence)
            .Select(r => new { r.BacklogId, r.BacklogName }).ToArrayAsync(cancellationToken).ConfigureAwait(false))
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
        // Replay only the revisions after the latest snapshot, which its ancestors rebuild. Without one, or when one of them
        // cannot be read, the replay starts at the first revision.
        IQueryable<BacklogSnapshot> saved = db.Set<BacklogSnapshot>().AsNoTracking()
            .Where(s => s.WorkspaceId == workspaceId && s.BacklogId == backlogId);
        List<BacklogSnapshot> chain = [];
        if (await saved.OrderByDescending(s => s.Sequence).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { } latest)
        {
            long[] ancestors = PlanReplay.Ancestors(latest.Payload);
            if (ancestors.Length > 0)
            {
                chain.AddRange(await saved.Where(s => ancestors.Contains(s.Sequence)).OrderBy(s => s.Sequence)
                    .ToArrayAsync(cancellationToken).ConfigureAwait(false));
            }

            chain.Add(latest);
        }

        PlanReplay replay = PlanReplay.Resume(chain) ?? new();
        long start = replay.Revision;
        await foreach (var row in workspace.Where(r => r.BacklogId == backlogId && r.Sequence > start).OrderBy(r => r.Sequence)
            .Select(r => new { r.Sequence, r.Payload, r.BacklogName }).AsAsyncEnumerable()
            .WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            replay.Apply(row.Sequence, row.Payload, row.BacklogName);
        }

        PlanSnapshot snapshot = new(replay.ToPlan(), choices, await catalogue(cancellationToken).ConfigureAwait(false));
        return new(snapshot, replay, start);
    }

    /// <summary>
    /// Stages a single revision under the caller's writer transaction. Replay precedes the version check.
    /// </summary>
    /// <remarks>
    /// When the revision leaves the interval of revisions after the latest snapshot, a snapshot at its sequence is staged with it.
    /// When a snapshot of the backlog cannot be read, the replay starts at the first revision and the staged snapshot holds the
    /// whole state as snapshot 1, so later reads start from it and never apply changes to the unreadable one.
    /// </remarks>
    public static async Task<PlanReceipt> AppendAsync(DbContext db, WriteIdentity identity,
        Func<CancellationToken, Task<PlanningCatalogue>> catalogue, Func<PlanSnapshot, Revision> admit, CancellationToken cancellationToken)
    {
        DbSet<BacklogRevision> rows = db.Set<BacklogRevision>();
        var prior = await rows.AsNoTracking().Where(r => r.WorkspaceId == identity.WorkspaceId && r.OperationId == identity.OperationId)
            .Select(r => new { r.WorkspaceId, r.OperationId, r.Sequence, r.BacklogId, r.Fingerprint, r.Actor })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (prior is not null)
        {
            return prior.Fingerprint == identity.Fingerprint && prior.Actor == identity.Actor
                ? new(prior.WorkspaceId, prior.OperationId, prior.Sequence, prior.BacklogId)
                : throw new BacklogConflictException("This operation ID was already used for a different edit.");
        }

        Loaded current = await LoadAsync(db, identity.WorkspaceId, identity.BacklogId, catalogue, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        Revision edit = admit(current.Snapshot);
        Guid destination = edit.CreatesBacklog ? identity.OperationId : identity.BacklogId;
        long sequence = edit.CreatesBacklog ? 1 : current.Snapshot.Plan.Revision + 1;
        string payload = JsonSerializer.Serialize(edit, JsonSerializerOptions.Web);
        rows.Add(new(identity.WorkspaceId, sequence, identity.OperationId, identity.Fingerprint,
            identity.Actor, identity.RecordedAt, payload, destination, edit.BacklogName));
        // A new backlog starts a history of its own. The replayed plan belongs to the backlog it was created from.
        if (!edit.CreatesBacklog && sequence - current.SnapshotSequence >= RevisionsPerSnapshot)
        {
            current.Replay.Apply(sequence, payload, edit.BacklogName);
            db.Set<BacklogSnapshot>().Add(new(identity.WorkspaceId, destination, sequence, current.Replay.Save()));
        }

        return new(identity.WorkspaceId, identity.OperationId, sequence, destination);
    }
}
