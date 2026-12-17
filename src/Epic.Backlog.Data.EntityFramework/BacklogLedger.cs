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
        // Only the revisions that name a backlog, in the order the naming read takes them, so that read does not grow with
        // the history. The filter is plain SQL that SQLite and SQL Server both accept.
        row.HasIndex(r => new { r.WorkspaceId, r.Sequence }, "IX_BacklogRevisions_Names").HasFilter("BacklogName IS NOT NULL");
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

    /// <param name="Snapshot">The replayed plan and its choices.</param>
    /// <param name="Replay">The replay that produced the plan, which an append continues.</param>
    /// <param name="SnapshotSequence">The sequence of the snapshot the replay resumed from, or 0.</param>
    /// <param name="LatestSnapshot">The sequence of the latest stored snapshot of the backlog, usable or not, or 0.</param>
    private sealed record Loaded(PlanSnapshot Snapshot, PlanReplay Replay, long SnapshotSequence, long LatestSnapshot);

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
        // Replay only the revisions after the latest snapshot, which its ancestors rebuild. Without one, when one of them cannot
        // be read, or when the latest was not saved with the revision at its sequence, the replay starts at the first revision.
        IQueryable<BacklogSnapshot> saved = db.Set<BacklogSnapshot>().AsNoTracking()
            .Where(s => s.WorkspaceId == workspaceId && s.BacklogId == backlogId);
        List<BacklogSnapshot> chain = [];
        BacklogSnapshot? latest = await saved.OrderByDescending(s => s.Sequence).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (latest is not null)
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
        IQueryable<BacklogRevision> history = workspace.Where(r => r.BacklogId == backlogId);
        if (!await ReplayAsync(history, replay, cancellationToken).ConfigureAwait(false))
        {
            replay = new();
            _ = await ReplayAsync(history, replay, cancellationToken).ConfigureAwait(false);
        }

        PlanSnapshot snapshot = new(replay.ToPlan(), choices, await catalogue(cancellationToken).ConfigureAwait(false));
        return new(snapshot, replay, replay.Snapshot, latest?.Sequence ?? 0);
    }

    /// <summary>
    /// Applies the revisions after the snapshot the replay resumed from, starting with the revision of that snapshot.
    /// </summary>
    /// <returns>
    /// <see langword="false"/> when the snapshot lies past the latest revision of its backlog or was not saved with the revision
    /// at its sequence. The replay is then unusable and the caller replays from the first revision.
    /// </returns>
    private static async Task<bool> ReplayAsync(IQueryable<BacklogRevision> history, PlanReplay replay, CancellationToken cancellationToken)
    {
        long start = replay.Snapshot;
        bool verified = start == 0;
        await foreach (var row in history.Where(r => r.Sequence >= start).OrderBy(r => r.Sequence)
            .Select(r => new { r.Sequence, r.OperationId, r.Payload, r.BacklogName }).AsAsyncEnumerable()
            .WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!verified)
            {
                if (!replay.WasSavedWith(row.Sequence, row.OperationId))
                {
                    return false;
                }

                verified = true;
                continue;
            }

            replay.Apply(row.Sequence, row.Payload, row.BacklogName);
        }

        return verified;
    }

    /// <summary>
    /// Stages a single revision under the caller's writer transaction. Replay precedes the version check.
    /// </summary>
    /// <remarks>
    /// When the revision leaves the interval of revisions after the latest snapshot, a snapshot at its sequence is staged with it.
    /// When a snapshot of the backlog cannot be read, the replay starts at the first revision and the staged snapshot holds the
    /// whole state as snapshot 1, so later reads start from it and never apply changes to the unreadable one. While the latest
    /// snapshot lies at or past the new revision, no snapshot is staged, so the insert never takes the key of a stored one.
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
        // A new backlog starts a history of its own. The replayed plan belongs to the backlog it was created from. A stored
        // snapshot at or past the new revision may hold the key the staged one would take, so none is staged until the history
        // passes it.
        if (!edit.CreatesBacklog && sequence - current.SnapshotSequence >= RevisionsPerSnapshot && sequence > current.LatestSnapshot)
        {
            current.Replay.Apply(sequence, payload, edit.BacklogName);
            db.Set<BacklogSnapshot>().Add(new(identity.WorkspaceId, destination, sequence, current.Replay.Save(identity.OperationId)));
        }

        return new(identity.WorkspaceId, identity.OperationId, sequence, destination);
    }
}
