using System.Text.Json;
using Epic.Backlog;
using Epic.Backlog.Data.Sql;
using Epic.Backlog.Domain;
using Epic.Infra.Sqlite;
using Epic.Modules.Designer.Composition;
using Epic.Testing;
using Microsoft.Data.Sqlite;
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
    private static readonly DateTimeOffset s_clock = new DateTimeOffset(2026, 12, 17, 9, 30, 15, TimeSpan.FromHours(1)).AddTicks(1234567);
    private readonly TemporaryDirectory _directory = new();

    private string Plans => Path.Combine(_directory.Path, "plans.db");

    /// <inheritdoc />
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// Ten revisions after the latest snapshot cost the same reads whether a thousand times more revisions precede it.
    /// </summary>
    [Test]
    [Arguments(0, 10)]
    [Arguments(9_989, 11)]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Read_TenRevisionsAfterTheLatestSnapshot_ReadsTenRevisionsWhateverTheHistory(int inserted, int appended,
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
        // The naming query finds no name. The history query returns ten revisions and then reports its end.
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
    [Arguments(9_989, 11)]
    [EpicRequirement("backlog-bounded-replay")]
    public async Task Append_TenRevisionsAfterTheLatestSnapshot_ReadsTenRevisionsWhateverTheHistory(int inserted, int appended,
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
        // The receipt check and the naming query find nothing. The history query returns ten revisions and then reports its end.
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

        string whole = Path.Combine(_directory.Path, "whole.db");
        await ExecuteAsync(Plans, "VACUUM INTO $copy", cancellationToken, ("$copy", whole));
        await ExecuteAsync(whole, "DELETE FROM BacklogSnapshots", cancellationToken);
        PlanSnapshot expected;
        await using (ServiceProvider replay = Store(whole))
        {
            expected = await replay.GetRequiredService<IPlanStore>().ReadAsync(s_workspace, s_workspace, cancellationToken);
        }

        using var reads = new RevisionReads(Plans);

        // Act
        PlanSnapshot actual = await store.ReadAsync(s_workspace, s_workspace, cancellationToken);

        // Assert
        await Assert.That(await SequencesAsync(Plans, "BacklogSnapshots", cancellationToken)).IsEquivalentTo([50L], CollectionOrdering.Matching);
        await Assert.That(reads.PerQuery).IsEquivalentTo([1, 6], CollectionOrdering.Matching);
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
        await Assert.That(reads.PerQuery).IsEquivalentTo([1, 1], CollectionOrdering.Matching);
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

    private static Guid Operation(long sequence) => new($"00000000-0000-0000-0000-{sequence:D12}");

    private static Revision Pilot(long sequence) => new(Milestone: new("m1", $"Pilot {sequence}"));

    private static Task<PlanReceipt> AppendAsync(IPlanStore store, long sequence, Revision revision, CancellationToken cancellationToken) =>
        store.AppendAsync(new WriteIdentity(s_workspace, Operation(sequence), Fingerprint, Actor, s_clock, s_workspace), null,
            _ => revision, cancellationToken);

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
        Revision[] renames = [.. Enumerable.Range(before.Length + 1, 50 - before.Length).Select(sequence => Pilot(sequence))];
        Revision[] after =
        [
            new(Scenario: new("R1", "orders", "s4")),
            new(Item: new("i1", "Build intake", "Work", "Planned", MilestoneId: "m1", RequirementIds: ["R1"])),
            new(Evidence: new(passed with { Id = "o2", Result = "Failed" }, "scope-2", Actor, s_clock.AddDays(1))),
            new(Decision: new("m1", null, "Rejected", "More work", "scope-2", Actor, s_clock.AddDays(1))),
            new(Milestone: new("m2", "Launch 55", DependsOn: ["m1"])),
        ];
        return [.. before, .. renames, .. after];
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
