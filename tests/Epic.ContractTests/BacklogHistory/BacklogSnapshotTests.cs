using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Backlog;
using Epic.Backlog.Data.EntityFramework;
using Epic.Backlog.Data.Sql;
using Epic.Backlog.Domain;
using Epic.Designer.Contracts;
using Epic.Infra.Sqlite;
using Epic.Modules.Designer.Composition;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests.BacklogHistory;

/// <summary>
/// Exercises the SQLite plan store on histories written through appends and, for long histories, inserted directly.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class BacklogSnapshotTests : IDisposable
{
    private const string Fingerprint = "fingerprint";
    private const string Actor = "reviewer";
    private static readonly Guid s_workspace = CatalogSeed.Workspace;
    private static readonly Guid s_otherWorkspace = new("10000000-0000-0000-0000-000000000020");
    private static readonly Guid s_second = new("20000000-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset s_clock = new DateTimeOffset(2026, 12, 17, 9, 30, 15, TimeSpan.FromHours(1)).AddTicks(1234567);
    private readonly TemporaryDirectory _directory = new();

    private string Plans => Path.Combine(_directory.Path, "plans.db");

    /// <inheritdoc />
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// Ten revisions from the latest snapshot on, its own revision included, cost the same reads whether a thousand times more
    /// revisions precede them.
    /// </summary>
    [Test]
    [Arguments(0, 10)]
    [Arguments(9_990, 10)]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Read_TenRevisionsFromTheLatestSnapshot_ReadsTenRevisionsWhateverTheHistory(int inserted, int appended,
        CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await InsertAsync(Plans, inserted, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        for (int sequence = inserted + 1; sequence <= inserted + appended; sequence++)
        {
            _ = await AppendAsync(store, sequence, Pilot(sequence), cancellationToken);
        }

        using var reads = new RevisionReads(Plans);

        // Act
        PlanSnapshot snapshot = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);

        // Assert
        // The naming query finds no name. The history query returns ten revisions, from the revision of the
        // latest snapshot on, and then reports its end.
        await Assert.That(reads.PerQuery).IsEquivalentTo([1, 11], CollectionOrdering.Matching);
        await Assert.That(snapshot.Plan.Revision).IsEqualTo(inserted + appended);
        await Assert.That(snapshot.Plan.Milestones).IsEquivalentTo([new Milestone("m1", $"Pilot {inserted + appended}")],
            CollectionOrdering.Matching);
    }

    /// <summary>
    /// The writer replays the same ten revisions inside its transaction, after a receipt check that finds nothing.
    /// </summary>
    [Test]
    [Arguments(0, 10)]
    [Arguments(9_990, 10)]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Append_TenRevisionsFromTheLatestSnapshot_ReadsTenRevisionsWhateverTheHistory(int inserted, int appended,
        CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await InsertAsync(Plans, inserted, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        for (int sequence = inserted + 1; sequence <= inserted + appended; sequence++)
        {
            _ = await AppendAsync(store, sequence, Pilot(sequence), cancellationToken);
        }

        int next = inserted + appended + 1;
        using var reads = new RevisionReads(Plans);

        // Act
        PlanReceipt receipt = await AppendAsync(store, next, Pilot(next), cancellationToken);

        // Assert
        // The receipt check and the naming query find nothing. The history query returns ten revisions, from
        // the revision of the latest snapshot on, and then reports its end.
        await Assert.That(reads.PerQuery).IsEquivalentTo([1, 1, 11], CollectionOrdering.Matching);
        await Assert.That(receipt).IsEqualTo(new PlanReceipt(s_workspace, Operation(next), next, s_workspace));
    }

    /// <summary>
    /// Records, links and their order are the same whether the replay resumes from a snapshot or starts at the first revision.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Read_FromASnapshot_EqualsTheReplayOfTheWholeHistory(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        Revision[] history = Varied();
        for (int index = 0; index < history.Length; index++)
        {
            _ = await AppendAsync(store, index + 1, history[index], cancellationToken);
        }

        PlanSnapshot expected = await WholeReplayAsync(cancellationToken);
        using var reads = new RevisionReads(Plans);

        // Act
        PlanSnapshot actual = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);

        // Assert
        await Assert.That(await SequencesAsync(Plans, "BacklogSnapshots", cancellationToken)).IsEquivalentTo([50L], CollectionOrdering.Matching);
        await Assert.That(reads.PerQuery).IsEquivalentTo([1, 7], CollectionOrdering.Matching);
        await Assert.That(JsonSerializer.Serialize(actual.Plan, JsonSerializerOptions.Web))
            .IsEqualTo(JsonSerializer.Serialize(expected.Plan, JsonSerializerOptions.Web));
        await Assert.That(actual.Plan.Revision).IsEqualTo(55L);
        // The link added after the snapshot takes the position of the link removed before it.
        await Assert.That(actual.Plan.Scenarios).IsEquivalentTo(
            [new ScenarioLink("R1", "orders", "s1"), new ScenarioLink("R1", "orders", "s4"), new ScenarioLink("R1", "orders", "s3")],
            CollectionOrdering.Matching);
    }

    /// <summary>
    /// A history written before snapshots existed is read from its first revision.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Read_HistoryWithoutSnapshot_ReplaysEveryRevision(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await InsertAsync(Plans, 120, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        using var reads = new RevisionReads(Plans);

        // Act
        PlanSnapshot snapshot = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);

        // Assert
        await Assert.That(reads.PerQuery).IsEquivalentTo([1, 121], CollectionOrdering.Matching);
        await Assert.That(snapshot.Plan.Revision).IsEqualTo(120L);
        await Assert.That(snapshot.Plan.Milestones).IsEquivalentTo([new Milestone("m1", "Pilot 120")], CollectionOrdering.Matching);
    }

    /// <summary>
    /// The first append to a long history without a snapshot stages one at its own revision, which later reads start from.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Append_HistoryWithoutSnapshot_StagesASnapshotAtTheNewRevision(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await InsertAsync(Plans, 120, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();

        // Act
        PlanReceipt receipt = await AppendAsync(store, 121, Pilot(121), cancellationToken);

        // Assert
        await Assert.That(receipt).IsEqualTo(new PlanReceipt(s_workspace, Operation(121), 121, s_workspace));
        await Assert.That(await SequencesAsync(Plans, "BacklogSnapshots", cancellationToken)).IsEquivalentTo([121L], CollectionOrdering.Matching);
        using var reads = new RevisionReads(Plans);
        PlanSnapshot after = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);
        await Assert.That(reads.PerQuery).IsEquivalentTo([1, 2], CollectionOrdering.Matching);
        await Assert.That(after.Plan.Revision).IsEqualTo(121L);
        await Assert.That(after.Plan.Milestones).IsEquivalentTo([new Milestone("m1", "Pilot 121")], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A missing revision after the snapshot makes the history unreadable, as it does without a snapshot.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Read_GapAfterTheSnapshot_RefusesTheHistory(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await InsertAsync(Plans, 49, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        _ = await AppendAsync(store, 50, Pilot(50), cancellationToken);
        await ExecuteAsync(Plans, """
            INSERT INTO BacklogRevisions (WorkspaceId, BacklogId, Sequence, OperationId, Fingerprint, Actor, RecordedAt, Payload)
            VALUES ($workspace, $workspace, 52, $operation, 'fingerprint', 'reviewer', 0, '{"milestone":{"id":"m1","title":"Pilot 52"}}')
            """, cancellationToken, ("$workspace", s_workspace.ToString("D")), ("$operation", Operation(52).ToString("D")));

        // Act
        Func<Task> act = () => store.ReadAsync(s_workspace, s_workspace, cancellationToken);

        // Assert
        await Assert.That(await SequencesAsync(Plans, "BacklogSnapshots", cancellationToken)).IsEquivalentTo([50L], CollectionOrdering.Matching);
        await Assert.That(act).ThrowsExactly<BacklogStorageException>().WithMessage("The planning history has a gap.", StringComparison.Ordinal);
    }

    /// <summary>
    /// An exact retry of the append that staged a snapshot returns its receipt and writes nothing.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Append_RetryOfTheSnapshotRevision_WritesNoSecondSnapshot(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await InsertAsync(Plans, 49, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        PlanReceipt original = await AppendAsync(store, 50, Pilot(50), cancellationToken);

        // Act
        PlanReceipt retry = await AppendAsync(store, 50, Pilot(50), cancellationToken);

        // Assert
        await Assert.That(retry).IsEqualTo(original);
        await Assert.That(await SequencesAsync(Plans, "BacklogSnapshots", cancellationToken)).IsEquivalentTo([50L], CollectionOrdering.Matching);
        await Assert.That((await SequencesAsync(Plans, "BacklogRevisions", cancellationToken)).Length).IsEqualTo(50);
    }

    /// <summary>
    /// A read of 10 and of 10,009 appended revisions reads the same 10 revisions: in the longer history, revision 10,000 of
    /// its latest snapshot and the nine after it. That history also reads snapshot 200 at revision 10,000, which takes two
    /// reads, and then its ancestors 128 and 192 at revisions 6,400 and 9,600 in a second query. Snapshot n is read with one
    /// row per set bit of n, so a history of 10,000 revisions reads at most 7 snapshot rows.
    /// </summary>
    [Test]
    [Arguments(10, new[] { 1 })]
    [Arguments(10_009, new[] { 2, 3 })]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Read_AppendedHistory_ReadsTheSnapshotChainAndTenRevisions(int appended, int[] snapshotReads,
        CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        await AppendPilotsAsync(Plans, appended, cancellationToken);
        using var revisions = new RevisionReads(Plans);
        using var snapshots = new RevisionReads(Plans, "BacklogSnapshots");

        // Act
        PlanSnapshot snapshot = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);

        // Assert
        // The naming query finds no name. The history query returns ten revisions and then reports its end.
        await Assert.That(revisions.PerQuery).IsEquivalentTo([1, 11], CollectionOrdering.Matching);
        await Assert.That(snapshots.PerQuery).IsEquivalentTo(snapshotReads, CollectionOrdering.Matching);
        await Assert.That(snapshot.Plan.Revision).IsEqualTo(appended);
        await Assert.That(snapshot.Plan.Milestones).IsEquivalentTo([new Milestone("m1", $"Pilot {appended}")], CollectionOrdering.Matching);
    }

    /// <summary>
    /// An append to 10 and to 10,009 appended revisions reads the same rows as a read, after a receipt check that finds nothing.
    /// </summary>
    [Test]
    [Arguments(10, new[] { 1 })]
    [Arguments(10_009, new[] { 2, 3 })]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Append_AppendedHistory_ReadsTheSnapshotChainAndTenRevisions(int appended, int[] snapshotReads,
        CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        await AppendPilotsAsync(Plans, appended, cancellationToken);
        using var revisions = new RevisionReads(Plans);
        using var snapshots = new RevisionReads(Plans, "BacklogSnapshots");

        // Act
        PlanReceipt receipt = await AppendAsync(store, appended + 1, Pilot(appended + 1), cancellationToken);

        // Assert
        await Assert.That(revisions.PerQuery).IsEquivalentTo([1, 1, 11], CollectionOrdering.Matching);
        await Assert.That(snapshots.PerQuery).IsEquivalentTo(snapshotReads, CollectionOrdering.Matching);
        await Assert.That(receipt).IsEqualTo(new PlanReceipt(s_workspace, Operation(appended + 1), appended + 1, s_workspace));
    }

    /// <summary>
    /// Snapshot k holds only the records and entries of the revisions after its parent, snapshot k &amp; (k - 1), and names
    /// the sequences of its ancestors. A record or entry is therefore held by at most log2(k) + 1 snapshots.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Append_EighthSnapshot_EachSnapshotHoldsTheChangesSinceItsParent(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        for (int sequence = 1; sequence < 400; sequence++)
        {
            _ = await AppendAsync(store, sequence, Growing(sequence), cancellationToken);
        }

        // Act
        _ = await AppendAsync(store, 400, Growing(400), cancellationToken);

        // Assert
        (long Sequence, string Payload)[] rows = await SnapshotsAsync(Plans, cancellationToken);
        await Assert.That(rows.Select(row => row.Sequence)).IsEquivalentTo([50L, 100L, 150L, 200L, 250L, 300L, 350L, 400L],
            CollectionOrdering.Matching);
        // Per snapshot: the revision after which its changes start, and the sequences of its ancestors.
        (int From, long[] Ancestors)[] expected = [(0, []), (0, []), (100, [100]), (0, []), (200, [200]), (200, [200]), (300, [200, 300]), (0, [])];
        for (int index = 0; index < rows.Length; index++)
        {
            using var payload = JsonDocument.Parse(rows[index].Payload);
            JsonElement root = payload.RootElement;
            int[] interval = [.. Enumerable.Range(expected[index].From + 1, (index + 1) * 50 - expected[index].From)];
            await Assert.That(root.GetProperty("number").GetInt64()).IsEqualTo(index + 1L);
            await Assert.That(root.GetProperty("ancestors").EnumerateArray().Select(a => a.GetInt64()))
                .IsEquivalentTo(expected[index].Ancestors, CollectionOrdering.Matching);
            await Assert.That(root.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()!))
                .IsEquivalentTo(interval.Where(n => n % 2 == 1).Select(n => $"i{n}"), CollectionOrdering.Matching);
            await Assert.That(root.GetProperty("evidence").EnumerateArray().Select(e => e.GetProperty("observation").GetProperty("id").GetString()!))
                .IsEquivalentTo(interval.Where(n => n % 2 == 0).Select(n => $"o{n}"), CollectionOrdering.Matching);
        }
    }

    /// <summary>
    /// Records, links, freed positions and their order are the same when the replay resumes from a snapshot and its ancestors.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Read_FromASnapshotAndItsAncestors_EqualsTheReplayOfTheWholeHistory(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        for (int sequence = 1; sequence <= 360; sequence++)
        {
            _ = await AppendAsync(store, sequence, Mixed(sequence), cancellationToken);
        }

        PlanSnapshot expected = await WholeReplayAsync(cancellationToken);
        using var revisions = new RevisionReads(Plans);
        using var snapshots = new RevisionReads(Plans, "BacklogSnapshots");

        // Act
        PlanSnapshot actual = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);

        // Assert
        // Snapshot 7 at revision 350 is read first, in two reads, then its ancestors 4 and 6 at revisions 200 and 300. The history
        // query returns revision 350 of the snapshot and the ten after it.
        await Assert.That(snapshots.PerQuery).IsEquivalentTo([2, 3], CollectionOrdering.Matching);
        await Assert.That(revisions.PerQuery).IsEquivalentTo([1, 12], CollectionOrdering.Matching);
        await Assert.That(actual.Plan.Scenarios).IsNotEmpty();
        await Assert.That(Json(actual.Plan)).IsEqualTo(Json(expected.Plan));
    }

    /// <summary>
    /// A read of a plan resumes only from the snapshots of that plan, not from those of another plan in the workspace.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Read_SnapshotOfAnotherBacklog_ReplaysTheOwnHistory(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await InsertAsync(Plans, 49, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        _ = await AppendAsync(store, 50, Pilot(50), cancellationToken);
        _ = await AppendAsync(store, s_workspace, s_workspace, s_second, new(BacklogName: "Second", CreatesBacklog: true), cancellationToken);
        _ = await AppendAsync(store, s_workspace, s_second, Operation(1_001), new(Milestone: new("m2", "Second 2")), cancellationToken);
        using var snapshots = new RevisionReads(Plans, "BacklogSnapshots");

        // Act
        PlanSnapshot snapshot = await store.ReadAsync(s_workspace, s_second, cancellationToken);

        // Assert
        await Assert.That(await SequencesAsync(Plans, "BacklogSnapshots", cancellationToken)).IsEquivalentTo([50L], CollectionOrdering.Matching);
        await Assert.That(snapshots.PerQuery).IsEquivalentTo([1], CollectionOrdering.Matching);
        await Assert.That(snapshot.Plan.Revision).IsEqualTo(2L);
        await Assert.That(snapshot.Plan.Milestones).IsEquivalentTo([new Milestone("m2", "Second 2")], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A read resumes only from the snapshots of its own workspace, even when a plan of another workspace has the same ID.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Read_SnapshotOfTheSameBacklogInAnotherWorkspace_ReplaysTheOwnHistory(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await AddWorkspaceAsync(Plans, s_otherWorkspace, cancellationToken);
        await InsertAsync(Plans, 49, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        _ = await AppendAsync(store, 50, Pilot(50), cancellationToken);
        // The plan created by this operation in the other workspace takes the ID of the main plan of the first workspace.
        _ = await AppendAsync(store, s_otherWorkspace, s_otherWorkspace, s_workspace, new(BacklogName: "Borrowed", CreatesBacklog: true),
            cancellationToken);
        _ = await AppendAsync(store, s_otherWorkspace, s_workspace, Operation(1_001), new(Milestone: new("m2", "Borrowed 2")), cancellationToken);
        using var snapshots = new RevisionReads(Plans, "BacklogSnapshots");

        // Act
        PlanSnapshot snapshot = await store.ReadAsync(s_otherWorkspace, s_workspace, cancellationToken);

        // Assert
        await Assert.That(await SequencesAsync(Plans, "BacklogSnapshots", cancellationToken)).IsEquivalentTo([50L], CollectionOrdering.Matching);
        await Assert.That(snapshots.PerQuery).IsEquivalentTo([1], CollectionOrdering.Matching);
        await Assert.That(snapshot.Plan.Revision).IsEqualTo(2L);
        await Assert.That(snapshot.Plan.Milestones).IsEquivalentTo([new Milestone("m2", "Borrowed 2")], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A plan created from a long history starts a history of its own and no snapshot, however many revisions its source replays.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Append_CreateBacklogFromALongHistory_StagesNoSnapshot(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await InsertAsync(Plans, 60, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();

        // Act
        PlanReceipt receipt = await AppendAsync(store, s_workspace, s_workspace, s_second, new(BacklogName: "Second", CreatesBacklog: true),
            cancellationToken);

        // Assert
        await Assert.That(receipt).IsEqualTo(new PlanReceipt(s_workspace, s_second, 1, s_second));
        await Assert.That(await SequencesAsync(Plans, "BacklogSnapshots", cancellationToken)).IsEmpty();
        PlanSnapshot created = await store.ReadAsync(s_workspace, s_second, cancellationToken);
        await Assert.That(created.Plan.Revision).IsEqualTo(1L);
        await Assert.That(created.Backlogs).IsEquivalentTo([new BacklogChoice(s_workspace, "Main"), new BacklogChoice(s_second, "Second")],
            CollectionOrdering.Matching);
    }

    /// <summary>
    /// A rename inside a snapshot interval, and a rename that is itself the revision that stages a snapshot, keep the name and the plan.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Append_RenameThatStagesASnapshot_KeepsTheNameAndThePlan(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await InsertAsync(Plans, 29, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        _ = await AppendAsync(store, 30, new(BacklogName: "Interval"), cancellationToken);
        for (int sequence = 31; sequence < 50; sequence++)
        {
            _ = await AppendAsync(store, sequence, Pilot(sequence), cancellationToken);
        }

        // Act
        PlanReceipt receipt = await AppendAsync(store, 50, new(BacklogName: "Snapshot"), cancellationToken);

        // Assert
        await Assert.That(receipt).IsEqualTo(new PlanReceipt(s_workspace, Operation(50), 50, s_workspace));
        await Assert.That(await SequencesAsync(Plans, "BacklogSnapshots", cancellationToken)).IsEquivalentTo([50L], CollectionOrdering.Matching);
        using var reads = new RevisionReads(Plans);
        PlanSnapshot after = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);
        // The naming query returns both renames. The history query returns only the revision of the snapshot.
        await Assert.That(reads.PerQuery).IsEquivalentTo([3, 2], CollectionOrdering.Matching);
        await Assert.That(after.Backlogs).IsEquivalentTo([new BacklogChoice(s_workspace, "Snapshot")], CollectionOrdering.Matching);
        await Assert.That(after.Plan.Revision).IsEqualTo(50L);
        await Assert.That(after.Plan.Milestones).IsEquivalentTo([new Milestone("m1", "Pilot 49")], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A latest snapshot that this build cannot use makes the read replay the whole history instead of failing.
    /// </summary>
    [Test]
    [Arguments("unknown format")]
    [Arguments("not JSON")]
    [Arguments("missing lists")]
    [Arguments("duplicate ID")]
    [Arguments("null element")]
    [Arguments("duplicate link")]
    [Arguments("position past the end")]
    [Arguments("occupied free slot")]
    [Arguments("free slot past the end")]
    [Arguments("wrong ancestor")]
    [Arguments("missing ancestor")]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Read_UnusableLatestSnapshot_ReplaysTheWholeHistory(string damage, CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        Revision[] history = Varied();
        for (int index = 0; index < history.Length; index++)
        {
            _ = await AppendAsync(store, index + 1, history[index], cancellationToken);
        }

        PlanSnapshot expected = await WholeReplayAsync(cancellationToken);
        await InsertSnapshotAsync(Plans, 53, Damaged(damage), cancellationToken);
        using var reads = new RevisionReads(Plans);

        // Act
        PlanSnapshot actual = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);

        // Assert
        await Assert.That(reads.PerQuery).IsEquivalentTo([1, 56], CollectionOrdering.Matching);
        await Assert.That(Json(actual.Plan)).IsEqualTo(Json(expected.Plan));
    }

    /// <summary>
    /// An append after an unusable snapshot replays the whole history and stages the whole plan as snapshot 1 without
    /// ancestors, so later reads start from it and never apply changes to the unusable one.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Append_AfterAnUnusableSnapshot_StagesTheWholePlanAsSnapshotOne(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        Revision[] history = Varied();
        for (int index = 0; index < history.Length; index++)
        {
            _ = await AppendAsync(store, index + 1, history[index], cancellationToken);
        }

        await InsertSnapshotAsync(Plans, 53, Damaged("unknown format"), cancellationToken);

        // Act
        PlanReceipt receipt = await AppendAsync(store, 56, Pilot(56), cancellationToken);

        // Assert
        await Assert.That(receipt).IsEqualTo(new PlanReceipt(s_workspace, Operation(56), 56, s_workspace));
        (long Sequence, string Payload)[] rows = await SnapshotsAsync(Plans, cancellationToken);
        await Assert.That(rows.Select(row => row.Sequence)).IsEquivalentTo([50L, 53L, 56L], CollectionOrdering.Matching);
        using var staged = JsonDocument.Parse(rows[^1].Payload);
        await Assert.That(staged.RootElement.GetProperty("number").GetInt64()).IsEqualTo(1L);
        await Assert.That(staged.RootElement.GetProperty("ancestors").GetArrayLength()).IsEqualTo(0);
        await Assert.That(staged.RootElement.GetProperty("evidence").GetArrayLength()).IsEqualTo(2);
        PlanSnapshot expected = await WholeReplayAsync(cancellationToken);
        using var reads = new RevisionReads(Plans);
        PlanSnapshot after = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);
        await Assert.That(reads.PerQuery).IsEquivalentTo([1, 2], CollectionOrdering.Matching);
        await Assert.That(Json(after.Plan)).IsEqualTo(Json(expected.Plan));
    }

    /// <summary>
    /// A latest snapshot past the latest revision of its plan, otherwise usable, makes the read replay the whole history
    /// instead of reporting a revision that does not exist.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Read_SnapshotPastTheLatestRevision_ReplaysTheWholeHistory(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        Revision[] history = Varied();
        for (int index = 0; index < history.Length; index++)
        {
            _ = await AppendAsync(store, index + 1, history[index], cancellationToken);
        }

        PlanSnapshot expected = await WholeReplayAsync(cancellationToken);
        await InsertSnapshotAsync(Plans, 60, await SavedWithAsync(Plans, 50, Operation(60), cancellationToken), cancellationToken);
        using var reads = new RevisionReads(Plans);

        // Act
        PlanSnapshot actual = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);

        // Assert
        // The history query from revision 60 finds nothing, so the replay reads all 55 revisions.
        await Assert.That(reads.PerQuery).IsEquivalentTo([1, 1, 56], CollectionOrdering.Matching);
        await Assert.That(actual.Plan.Revision).IsEqualTo(55L);
        await Assert.That(Json(actual.Plan)).IsEqualTo(Json(expected.Plan));
    }

    /// <summary>
    /// Appends after a snapshot past the latest revision replay the whole history and stage no snapshot at or before its
    /// sequence, which it holds. Once the history reaches that sequence, the snapshot is still unusable, because it was not
    /// saved with the revision there, and the next append stages the whole plan as snapshot 1.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Append_AfterASnapshotPastTheLatestRevision_StagesSnapshotOnePastIt(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        Revision[] history = Varied();
        for (int index = 0; index < history.Length; index++)
        {
            _ = await AppendAsync(store, index + 1, history[index], cancellationToken);
        }

        // Saved with revision 57 of a history that was replaced.
        await InsertSnapshotAsync(Plans, 57, await SavedWithAsync(Plans, 50, Operation(9_057), cancellationToken), cancellationToken);

        // Act
        PlanReceipt[] receipts =
        [
            await AppendAsync(store, 56, Pilot(56), cancellationToken),
            await AppendAsync(store, 57, Pilot(57), cancellationToken),
            await AppendAsync(store, 58, Pilot(58), cancellationToken),
        ];

        // Assert
        await Assert.That(receipts.Select(receipt => receipt.Revision)).IsEquivalentTo([56L, 57L, 58L], CollectionOrdering.Matching);
        (long Sequence, string Payload)[] rows = await SnapshotsAsync(Plans, cancellationToken);
        await Assert.That(rows.Select(row => row.Sequence)).IsEquivalentTo([50L, 57L, 58L], CollectionOrdering.Matching);
        using var staged = JsonDocument.Parse(rows[^1].Payload);
        await Assert.That(staged.RootElement.GetProperty("number").GetInt64()).IsEqualTo(1L);
        await Assert.That(staged.RootElement.GetProperty("ancestors").GetArrayLength()).IsEqualTo(0);
        PlanSnapshot expected = await WholeReplayAsync(cancellationToken);
        using var reads = new RevisionReads(Plans);
        PlanSnapshot after = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);
        await Assert.That(reads.PerQuery).IsEquivalentTo([1, 2], CollectionOrdering.Matching);
        await Assert.That(after.Plan.Revision).IsEqualTo(58L);
        await Assert.That(Json(after.Plan)).IsEqualTo(Json(expected.Plan));
    }

    /// <summary>
    /// The naming read searches the index of the naming revisions of the workspace in sequence order, so it neither visits the
    /// other revisions nor sorts.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Read_LongHistory_NamingQuerySearchesTheNamingIndex(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(Plans, cancellationToken);
        await InsertAsync(Plans, 100, cancellationToken);
        await using ServiceProvider services = Store(Plans);
        IPlanStore store = services.GetRequiredService<IPlanStore>();
        _ = await AppendAsync(store, s_workspace, s_workspace, s_second, new(BacklogName: "Second", CreatesBacklog: true), cancellationToken);
        using var reads = new RevisionReads(Plans);

        // Act
        PlanSnapshot snapshot = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);

        // Assert
        RevisionReads.Query naming = reads.Queries.Single(query => query.Text.Contains("IS NOT NULL", StringComparison.Ordinal));
        await Assert.That(await QueryPlanAsync(Plans, naming, cancellationToken))
            .IsEquivalentTo(["SEARCH b USING INDEX IX_BacklogRevisions_Names (WorkspaceId=?)"], CollectionOrdering.Matching);
        await Assert.That(snapshot.Backlogs).IsEquivalentTo([new BacklogChoice(s_workspace, "Main"), new BacklogChoice(s_second, "Second")],
            CollectionOrdering.Matching);
    }


    private static string Json(Plan plan) => JsonSerializer.Serialize(plan, JsonSerializerOptions.Web);

    /// <summary>
    /// Appends milestone edits 1 to <paramref name="count"/> through the ledger, with the snapshots it stages, in one transaction.
    /// </summary>
    /// <remarks>
    /// The plan store commits each append on its own, which makes a long history slow to write. The rows are the same.
    /// </remarks>
    private static async Task AppendPilotsAsync(string path, int count, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<LedgerContext>();
        EpicDatabase.Configure(options, path);
        await using var db = new LedgerContext(options.Options);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        for (int sequence = 1; sequence <= count; sequence++)
        {
            Revision revision = Pilot(sequence);
            _ = await BacklogLedger.AppendAsync(db, new WriteIdentity(s_workspace, Operation(sequence), Fingerprint, Actor, s_clock, s_workspace),
                _ => Task.FromResult(new PlanningCatalogue([])), _ => revision, cancellationToken);
            _ = await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// A new item at each odd revision and a new observation at each even one, so every snapshot interval adds records and entries.
    /// </summary>
    private static Revision Growing(int sequence) => sequence % 2 == 1
        ? new(Item: new($"i{sequence}", $"Item {sequence}"))
        : new(Evidence: new(Passed($"o{sequence}"), $"scope-{sequence}", Actor, s_clock));

    /// <summary>
    /// Every kind of change, edits of earlier records and links that are added, removed and added again across snapshot intervals.
    /// </summary>
    private static Revision Mixed(int sequence) => (sequence % 8) switch
    {
        0 => new(Item: new($"i{sequence % 13}", $"Item {sequence}")),
        1 => new(Milestone: new($"m{sequence % 3}", $"Milestone {sequence}")),
        2 or 5 => new(Scenario: new("R1", "orders", $"s{sequence * 7 % 11}", Linked: sequence % 3 != 0)),
        3 => new(Evidence: new(Passed($"o{sequence}"), $"scope-{sequence}", Actor, s_clock)),
        4 => sequence % 16 == 4
            ? new(Gate: new($"g{sequence % 5}", "m0", $"Gate {sequence}", "Orders are accepted"))
            : new(Test: new($"t{sequence % 7}", "g4", $"Test {sequence}", "The order is stored")),
        6 => new(Baseline: new("m0", $"Baseline {sequence}", [new("R1", $"Wording {sequence}")], Actor, s_clock)),
        _ => new(Decision: new("m0", null, "Approved", $"Reason {sequence}", $"scope-{sequence}", Actor, s_clock)),
    };

    private static Observation Passed(string id) => new(id, "g1", "Test", "t1", "Verification", "Passed", "Accepted", "CI", "Local", "abc123");

    /// <summary>
    /// A snapshot payload at revision 53, saved with its operation, that this build cannot use. Every other part of it is valid.
    /// </summary>
    private static string Damaged(string damage)
    {
        const string link = """{"requirementId":"R1","domainId":"orders","scenarioId":"s1","linked":true}""";
        (int format, long number, string ancestors, string milestones, string scenarios, string freed, string evidence) = damage switch
        {
            "unknown format" => (2, 1L, "[]", "[]", "[]", "[]", "[]"),
            "duplicate ID" => (1, 1L, "[]", """[{"id":"m1","title":"A"},{"id":"m1","title":"B"}]""", "[]", "[]", "[]"),
            "null element" => (1, 1L, "[]", "[]", "[]", "[]", "[null]"),
            "duplicate link" => (1, 1L, "[]", "[]", $$"""[{"position":0,"link":{{link}}},{"position":1,"link":{{link}}}]""", "[]", "[]"),
            "position past the end" => (1, 1L, "[]", "[]", $$"""[{"position":1,"link":{{link}}}]""", "[]", "[]"),
            "occupied free slot" => (1, 1L, "[]", "[]", $$"""[{"position":0,"link":{{link}}}]""", "[0]", "[]"),
            "free slot past the end" => (1, 1L, "[]", "[]", "[]", "[3]", "[]"),
            // Snapshot 3 must follow snapshot 2, but revision 50 holds snapshot 1.
            "wrong ancestor" => (1, 3L, "[50]", "[]", "[]", "[]", "[]"),
            "missing ancestor" => (1, 3L, "[40]", "[]", "[]", "[]", "[]"),
            _ => (0, 0L, "", "", "", "", ""),
        };
        return damage switch
        {
            "not JSON" => "{not JSON",
            "missing lists" => """{"format":1,"number":1,"operation":"00000000-0000-0000-0000-000000000053","ancestors":[]}""",
            _ => $$"""
                {"format":{{format}},"number":{{number}},"operation":"00000000-0000-0000-0000-000000000053","ancestors":{{ancestors}},
                "milestones":{{milestones}},"gates":[],"tests":[],
                "items":[],"scenarios":{{scenarios}},"keptFreeSlots":0,"freedSlots":{{freed}},"evidence":{{evidence}},"baselines":[],
                "decisions":[]}
                """,
        };
    }

    /// <summary>
    /// Reads the plan from a copy of the database without snapshots, so the replay starts at the first revision.
    /// </summary>
    private async Task<PlanSnapshot> WholeReplayAsync(CancellationToken cancellationToken)
    {
        string whole = Path.Combine(_directory.Path, $"whole-{Guid.NewGuid():N}.db");
        await ExecuteAsync(Plans, "VACUUM INTO $copy", cancellationToken, ("$copy", whole));
        await ExecuteAsync(whole, "DELETE FROM BacklogSnapshots", cancellationToken);
        await using ServiceProvider replay = Store(whole);
        return await replay.GetRequiredService<IPlanStore>().ReadAsync(s_workspace, s_workspace, cancellationToken);
    }

    private static Task InsertSnapshotAsync(string path, long sequence, string payload, CancellationToken cancellationToken) =>
        ExecuteAsync(path, "INSERT INTO BacklogSnapshots (WorkspaceId, BacklogId, Sequence, Payload) VALUES ($workspace, $workspace, $sequence, $payload)",
            cancellationToken, ("$workspace", s_workspace.ToString("D")), ("$sequence", sequence), ("$payload", payload));

    /// <summary>
    /// The payload of the stored snapshot at <paramref name="sequence"/>, as if it had been saved with <paramref name="operation"/>.
    /// </summary>
    private static async Task<string> SavedWithAsync(string path, long sequence, Guid operation, CancellationToken cancellationToken)
    {
        (long _, string payload) = (await SnapshotsAsync(path, cancellationToken)).Single(row => row.Sequence == sequence);
        JsonNode node = JsonNode.Parse(payload)!;
        node["operation"] = operation.ToString("D");
        return node.ToJsonString();
    }

    /// <summary>
    /// The steps SQLite plans for a recorded query, with the parameter values it ran with.
    /// </summary>
    private static async Task<string[]> QueryPlanAsync(string path, RevisionReads.Query query, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path));
        await connection.OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"EXPLAIN QUERY PLAN {query.Text}";
        foreach ((string name, object? value) in query.Parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        var steps = new List<string>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            steps.Add(reader.GetString(reader.GetOrdinal("detail")));
        }

        return [.. steps];
    }

    private static Task AddWorkspaceAsync(string path, Guid workspace, CancellationToken cancellationToken) =>
        ExecuteAsync(path, "INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES ($workspace, $organization, 'other-workspace', 'Other workspace')",
            cancellationToken, ("$workspace", workspace.ToString("D")), ("$organization", WorkspaceCatalogScope.OrganizationId.ToString("D")));

    private static async Task<(long Sequence, string Payload)[]> SnapshotsAsync(string path, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path));
        await connection.OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Sequence, Payload FROM BacklogSnapshots ORDER BY Sequence";
        var rows = new List<(long, string)>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add((reader.GetInt64(0), reader.GetString(1)));
        }

        return [.. rows];
    }

    private static Guid Operation(long sequence) => new($"00000000-0000-0000-0000-{sequence:D12}");

    private static Revision Pilot(long sequence) => new(Milestone: new("m1", $"Pilot {sequence}"));

    private static Task<PlanReceipt> AppendAsync(IPlanStore store, long sequence, Revision revision, CancellationToken cancellationToken) =>
        AppendAsync(store, s_workspace, s_workspace, Operation(sequence), revision, cancellationToken);

    private static Task<PlanReceipt> AppendAsync(IPlanStore store, Guid workspace, Guid backlog, Guid operation, Revision revision,
        CancellationToken cancellationToken) =>
        store.AppendAsync(new WriteIdentity(workspace, operation, Fingerprint, Actor, s_clock, backlog), null, _ => revision, cancellationToken);

    /// <summary>
    /// Every kind of change, with a removed link before revision 50 and a new link after it.
    /// </summary>
    private static Revision[] Varied()
    {
        Observation passed = new("o1", "g1", "Test", "t1", "Verification", "Passed", "Accepted", "CI", "Local", "abc123");
        Revision[] before =
        [
            new(Milestone: new("m1", "Pilot", "2027-01-31", "Orders flow", "Ops")),
            new(Milestone: new("m2", "Launch", DependsOn: ["m1"])),
            new(Gate: new("g1", "m1", "Orders accepted", "All orders are accepted", [new("R1", "Explicit", true, Source: "Contract")])),
            new(Test: new("t1", "g1", "Accept an order", "The order is stored", "R1", "AT-1")),
            new(Item: new("i1", "Build intake", "Work", "Proposed", MilestoneId: "m1", RequirementIds: ["R1"])),
            new(Scenario: new("R1", "orders", "s1")),
            new(Scenario: new("R1", "orders", "s2")),
            new(Scenario: new("R1", "orders", "s3")),
            new(Scenario: new("R1", "orders", "s2", Linked: false)),
            new(Evidence: new(passed, "scope-1", Actor, s_clock)),
            new(Baseline: new("m1", "Reviewed", [new("R1", "All orders are accepted")], Actor, s_clock)),
            new(Decision: new("m1", "g1", "Approved", "Ready", "scope-1", Actor, s_clock)),
        ];
        Revision[] milestoneEdits = [.. Enumerable.Range(before.Length + 1, 50 - before.Length).Select(sequence => Pilot(sequence))];
        Revision[] after =
        [
            new(Scenario: new("R1", "orders", "s4")),
            new(Item: new("i1", "Build intake", "Work", "Planned", MilestoneId: "m1", RequirementIds: ["R1"])),
            new(Evidence: new(passed with { Id = "o2", Result = "Failed" }, "scope-2", Actor, s_clock.AddDays(1))),
            new(Decision: new("m1", null, "Rejected", "More work", "scope-2", Actor, s_clock.AddDays(1))),
            new(Milestone: new("m2", "Launch 55", DependsOn: ["m1"])),
        ];
        return [.. before, .. milestoneEdits, .. after];
    }

    private static async Task PrepareAsync(string path, CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(path, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(path, cancellationToken: cancellationToken);
    }

    private static ServiceProvider Store(string path)
    {
        var services = new ServiceCollection();
        LocalDesignerModule.AddCatalogue(services, path);
        services.AddBacklogPersistence(path);
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Writes revisions 1 to <paramref name="count"/> of the main plan as a build without snapshots left them.
    /// </summary>
    private static Task InsertAsync(string path, int count, CancellationToken cancellationToken) =>
        count == 0 ? Task.CompletedTask : ExecuteAsync(path, """
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < $count)
            INSERT INTO BacklogRevisions (WorkspaceId, BacklogId, Sequence, OperationId, Fingerprint, Actor, RecordedAt, Payload)
            SELECT $workspace, $workspace, i, printf('00000000-0000-0000-0000-%012d', i), 'fingerprint', 'reviewer', 0,
                '{"milestone":{"id":"m1","title":"Pilot ' || i || '"}}'
            FROM n
            """, cancellationToken, ("$count", count), ("$workspace", s_workspace.ToString("D")));

    private static async Task ExecuteAsync(string path, string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path));
        await connection.OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        _ = await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<long[]> SequencesAsync(string path, string table, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path));
        await connection.OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT Sequence FROM {table} ORDER BY Sequence";
        var sequences = new List<long>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            sequences.Add(reader.GetInt64(0));
        }

        return [.. sequences];
    }
}
