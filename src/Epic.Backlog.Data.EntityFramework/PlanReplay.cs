using System.Text.Json;
using Epic.Backlog.Domain;

namespace Epic.Backlog.Data.EntityFramework;

/// <summary>
/// Applies revisions in sequence order. A replay resumed from saved snapshots lists the plan exactly as a replay from the start.
/// </summary>
/// <remarks>
/// <para>
/// The snapshots of a backlog are numbered 1, 2, 3 and so on. Snapshot <c>i</c> holds only the changes since its parent,
/// snapshot <c>i &amp; (i - 1)</c>, or since the empty plan when that is 0: the records whose value changed, the scenario
/// positions that changed, the freed positions pushed since then and the observations, baselines and decisions added since then.
/// </para>
/// <para>
/// The latest snapshot and its ancestors rebuild the state: one row for each set bit of its number, so at most
/// log2(i) + 1 rows. Snapshot <c>i</c> covers the revisions of <c>i &amp; -i</c> snapshot intervals, so each revision is held by
/// at most log2(i) + 1 snapshots and storage grows as n log n rather than with the square of the history.
/// </para>
/// </remarks>
internal sealed class PlanReplay
{
    /// <summary>
    /// The snapshot format this build writes. A snapshot in any other format is unreadable to this build.
    /// </summary>
    private const int CurrentFormat = 1;

    /// <summary>
    /// A snapshot number has at most this many set bits, so no valid snapshot lists more ancestors.
    /// </summary>
    private const int MaximumAncestors = 62;

    private readonly Dictionary<string, Milestone> _milestones = [];
    private readonly Dictionary<string, Gate> _gates = [];
    private readonly Dictionary<string, AcceptanceTest> _tests = [];
    private readonly Dictionary<string, BacklogItem> _items = [];
    private readonly Dictionary<(string Requirement, string Domain, string Scenario), int> _scenarioSlots = [];
    private readonly List<ScenarioLink?> _scenarios = [];
    private readonly List<int> _freeScenarioSlots = [];
    private readonly List<Evidence> _evidence = [];
    private readonly List<Baseline> _baselines = [];
    private readonly List<Decision> _decisions = [];
    private readonly List<(long Sequence, long Number)> _chain = [];
    private readonly HashSet<string> _changedMilestones = [];
    private readonly HashSet<string> _changedGates = [];
    private readonly HashSet<string> _changedTests = [];
    private readonly HashSet<string> _changedItems = [];
    private readonly SortedSet<int> _changedSlots = [];
    private int _keptFreeSlots;
    private int _savedEvidence;
    private int _savedBaselines;
    private int _savedDecisions;
    private Guid _operation;

    /// <summary>
    /// The sequence of the last applied revision.
    /// </summary>
    public long Revision { get; private set; }

    /// <summary>
    /// The sequence of the snapshot this replay resumed from, or 0 when it started at the first revision.
    /// </summary>
    public long Snapshot => _chain.Count == 0 ? 0 : _chain[^1].Sequence;

    /// <summary>
    /// Whether the snapshot this replay resumed from was saved with the revision at <paramref name="sequence"/>, whose
    /// operation is <paramref name="operation"/>.
    /// </summary>
    /// <remarks>
    /// A snapshot past the latest revision of its backlog, or one left by a history that was replaced, matches no revision.
    /// </remarks>
    public bool WasSavedWith(long sequence, Guid operation) => sequence == Snapshot && operation == _operation;

    /// <summary>
    /// The sequences of the snapshots that the latest snapshot of a backlog was saved against.
    /// </summary>
    /// <returns>The ancestors in sequence order, or an empty list when the payload is unreadable.</returns>
    public static long[] Ancestors(string payload) =>
        Read(payload) is { Ancestors: { Length: <= MaximumAncestors } ancestors } ? ancestors : [];

    /// <summary>
    /// Applies the latest snapshot of one backlog and its ancestors in sequence order and continues after the latest one.
    /// </summary>
    /// <remarks>
    /// Without snapshots the replay starts at the first revision. The replay records the changes since the parent of the next
    /// snapshot, so <see cref="Save"/> can stage it.
    /// </remarks>
    /// <returns>
    /// The resumed replay, or <see langword="null"/> when a snapshot is unreadable, in an unknown format, not the ancestor
    /// it claims to be or inconsistent with the state before it. The caller then replays from the first revision.
    /// </returns>
    public static PlanReplay? Resume(IReadOnlyList<BacklogSnapshot> chain)
    {
        var replay = new PlanReplay();
        if (chain.Count == 0)
        {
            return replay;
        }

        var deltas = new Delta[chain.Count];
        for (int position = 0; position < chain.Count; position++)
        {
            long parent = position == 0 ? 0 : deltas[position - 1].Number;
            if (Read(chain[position].Payload) is not { Number: > 0 and < long.MaxValue, Operation: not null, Ancestors: { } ancestors } delta
                || Parent(delta.Number) != parent || chain[position].Sequence <= (position == 0 ? 0 : chain[position - 1].Sequence)
                || !ancestors.SequenceEqual(chain.Take(position).Select(snapshot => snapshot.Sequence)))
            {
                return null;
            }

            deltas[position] = delta;
        }

        // The next snapshot holds the changes since its parent, which is this chain's empty start or one of its snapshots.
        long tracked = Parent(deltas[^1].Number + 1);
        for (int position = 0; position < chain.Count; position++)
        {
            if (!replay.TryAdd(deltas[position]))
            {
                return null;
            }

            replay.Revision = chain[position].Sequence;
            replay._chain.Add((chain[position].Sequence, deltas[position].Number));
            if (deltas[position].Number == tracked)
            {
                replay.Track();
            }
        }

        replay._operation = deltas[^1].Operation!.Value;
        return replay.FreeSlotsAreConsistent() ? replay : null;
    }

    /// <summary>
    /// Applies the next revision. A missing sequence or an unknown change makes the history unreadable.
    /// </summary>
    public void Apply(long sequence, string payload, string? backlogName)
    {
        if (sequence != Revision + 1)
        {
            throw new BacklogStorageException("The planning history has a gap.");
        }

        Revision = sequence;
        switch (JsonSerializer.Deserialize<Revision>(payload, JsonSerializerOptions.Web))
        {
            case { Milestone: { } milestone }: Set(_milestones, _changedMilestones, milestone.Id, milestone); break;
            case { Gate: { } gate }: Set(_gates, _changedGates, gate.Id, gate); break;
            case { Test: { } test }: Set(_tests, _changedTests, test.Id, test); break;
            case { Item: { } item }: Set(_items, _changedItems, item.Id, item); break;
            case { Scenario: { } link }: Link(link); break;
            case { Evidence: { } record }: _evidence.Add(record); break;
            case { Baseline: { } baseline }: _baselines.Add(baseline); break;
            case { Decision: { } decision }: _decisions.Add(decision); break;
            case { BacklogName: { } name } when backlogName == name: break;
            default: throw new BacklogStorageException("The planning history contains an unreadable change.");
        }
    }

    /// <summary>
    /// Copies the current state, so later revisions do not change the returned plan.
    /// </summary>
    public Plan ToPlan() => new(Revision, [.. _milestones.Values], [.. _gates.Values], [.. _tests.Values], [.. _items.Values],
        [.. _scenarios.OfType<ScenarioLink>()], [.. _evidence], [.. _baselines], [.. _decisions]);

    /// <summary>
    /// Serializes the next snapshot: the changes since its parent, including the positions that later scenario links will take.
    /// </summary>
    /// <remarks>
    /// Changed records keep the order of the plan, so a resumed replay adds new records in the order of the original one.
    /// A replay that started at the first revision saves the whole state as snapshot 1.
    /// </remarks>
    /// <param name="operation">The operation of the last applied revision, which the snapshot is saved with.</param>
    public string Save(Guid operation)
    {
        long number = (_chain.Count == 0 ? 0 : _chain[^1].Number) + 1;
        long parent = Parent(number);
        return JsonSerializer.Serialize(new Delta(CurrentFormat, number, operation,
            [.. _chain.Where(snapshot => snapshot.Number <= parent).Select(snapshot => snapshot.Sequence)],
            Changed(_milestones, _changedMilestones), Changed(_gates, _changedGates), Changed(_tests, _changedTests),
            Changed(_items, _changedItems), [.. _changedSlots.Select(position => new ScenarioSlot(position, _scenarios[position]))],
            _keptFreeSlots, [.. _freeScenarioSlots.Skip(_keptFreeSlots)],
            [.. _evidence.Skip(_savedEvidence)], [.. _baselines.Skip(_savedBaselines)], [.. _decisions.Skip(_savedDecisions)]),
            JsonSerializerOptions.Web);
    }

    /// <summary>
    /// Clears the lowest set bit: the snapshot whose state a snapshot's changes apply to, or 0 for the empty plan.
    /// </summary>
    private static long Parent(long number) => number & (number - 1);

    private static T[] Changed<T>(Dictionary<string, T> records, HashSet<string> changed) =>
        [.. records.Where(record => changed.Contains(record.Key)).Select(record => record.Value)];

    private static void Set<T>(Dictionary<string, T> records, HashSet<string> changed, string id, T record)
    {
        records[id] = record;
        changed.Add(id);
    }

    private static Delta? Read(string payload)
    {
        try
        {
            return JsonSerializer.Deserialize<Delta>(payload, JsonSerializerOptions.Web) is { Format: CurrentFormat } delta ? delta : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Starts recording changes from the current state.
    /// </summary>
    private void Track()
    {
        _changedMilestones.Clear();
        _changedGates.Clear();
        _changedTests.Clear();
        _changedItems.Clear();
        _changedSlots.Clear();
        _keptFreeSlots = _freeScenarioSlots.Count;
        _savedEvidence = _evidence.Count;
        _savedBaselines = _baselines.Count;
        _savedDecisions = _decisions.Count;
    }

    /// <summary>
    /// Adds a snapshot to the state and records its changes. A missing list, a missing element, a repeated ID or a position
    /// out of order makes it unreadable.
    /// </summary>
    /// <remarks>
    /// The state may be partly changed when this returns <see langword="false"/>. The caller then discards the replay.
    /// </remarks>
    private bool TryAdd(Delta delta)
    {
        if (delta is not
            {
                Milestones: { } milestones, Gates: { } gates, Tests: { } tests, Items: { } items, Scenarios: { } slots,
                FreedSlots: { } freed, Evidence: { } evidence, Baselines: { } baselines, Decisions: { } decisions
            }
            || delta.KeptFreeSlots < 0 || delta.KeptFreeSlots > _freeScenarioSlots.Count
            || evidence.Any(e => e is null) || baselines.Any(b => b is null) || decisions.Any(d => d is null)
            || !TryAdd(_milestones, _changedMilestones, milestones, m => m.Id) || !TryAdd(_gates, _changedGates, gates, g => g.Id)
            || !TryAdd(_tests, _changedTests, tests, t => t.Id) || !TryAdd(_items, _changedItems, items, i => i.Id)
            || !TrySetSlots(slots))
        {
            return false;
        }

        _keptFreeSlots = Math.Min(_keptFreeSlots, delta.KeptFreeSlots);
        _freeScenarioSlots.RemoveRange(delta.KeptFreeSlots, _freeScenarioSlots.Count - delta.KeptFreeSlots);
        _freeScenarioSlots.AddRange(freed);
        _evidence.AddRange(evidence);
        _baselines.AddRange(baselines);
        _decisions.AddRange(decisions);
        return true;
    }

    private static bool TryAdd<T>(Dictionary<string, T> records, HashSet<string> changed, T[] delta, Func<T, string?> id) where T : class
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (T record in delta)
        {
            if (record is null || id(record) is not { } key || !seen.Add(key))
            {
                return false;
            }

            Set(records, changed, key, record);
        }

        return true;
    }

    /// <summary>
    /// Sets changed positions in ascending order. The position after the last one extends the list. A link holds one position only.
    /// </summary>
    private bool TrySetSlots(ScenarioSlot[] slots)
    {
        int previous = -1;
        foreach (ScenarioSlot slot in slots)
        {
            if (slot is null || slot.Position <= previous
                || slot.Link is { Linked: false } or { RequirementId: null } or { DomainId: null } or { ScenarioId: null })
            {
                return false;
            }

            previous = slot.Position;
        }

        // Release the links that leave their positions first, so a link may move to a lower position within one snapshot.
        foreach (ScenarioSlot slot in slots)
        {
            if (slot.Position < _scenarios.Count && _scenarios[slot.Position] is { } old)
            {
                _scenarioSlots.Remove(Key(old));
            }
        }

        foreach (ScenarioSlot slot in slots)
        {
            if (slot.Position < _scenarios.Count)
            {
                _scenarios[slot.Position] = slot.Link;
            }
            else if (slot.Position == _scenarios.Count)
            {
                _scenarios.Add(slot.Link);
            }
            else
            {
                return false;
            }

            _changedSlots.Add(slot.Position);
            if (slot.Link is { } link && !_scenarioSlots.TryAdd(Key(link), slot.Position))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Every free position is empty and listed once, and every empty position is free.
    /// </summary>
    private bool FreeSlotsAreConsistent()
    {
        var free = new HashSet<int>();
        foreach (int slot in _freeScenarioSlots)
        {
            if (slot < 0 || slot >= _scenarios.Count || _scenarios[slot] is not null || !free.Add(slot))
            {
                return false;
            }
        }

        return free.Count == _scenarios.Count(link => link is null);
    }

    private static (string, string, string) Key(ScenarioLink link) => (link.RequirementId, link.DomainId, link.ScenarioId);

    /// <summary>
    /// Keeps the order a dictionary gave scenario links before snapshots existed: a new link takes the most recently freed position.
    /// </summary>
    private void Link(ScenarioLink link)
    {
        (string, string, string) key = Key(link);
        if (!link.Linked)
        {
            if (_scenarioSlots.Remove(key, out int removed))
            {
                _scenarios[removed] = null;
                _freeScenarioSlots.Add(removed);
                _changedSlots.Add(removed);
            }

            return;
        }

        if (_scenarioSlots.TryGetValue(key, out int existing))
        {
            _scenarios[existing] = link;
            _changedSlots.Add(existing);
            return;
        }

        int slot;
        if (_freeScenarioSlots.Count > 0)
        {
            slot = _freeScenarioSlots[^1];
            _freeScenarioSlots.RemoveAt(_freeScenarioSlots.Count - 1);
            _keptFreeSlots = Math.Min(_keptFreeSlots, _freeScenarioSlots.Count);
            _scenarios[slot] = link;
        }
        else
        {
            slot = _scenarios.Count;
            _scenarios.Add(link);
        }

        _scenarioSlots.Add(key, slot);
        _changedSlots.Add(slot);
    }

    /// <summary>
    /// The changes since the parent of snapshot <see cref="Number"/>, whose sequence is the last of <see cref="Ancestors"/>, up to
    /// the revision of <see cref="Operation"/>.
    /// </summary>
    /// <remarks>
    /// A damaged payload may omit any list or element, so each is checked before it is used.
    /// </remarks>
    private sealed record Delta(int Format, long Number, Guid? Operation, long[]? Ancestors, Milestone[]? Milestones, Gate[]? Gates,
        AcceptanceTest[]? Tests, BacklogItem[]? Items, ScenarioSlot[]? Scenarios, int KeptFreeSlots, int[]? FreedSlots,
        Evidence[]? Evidence, Baseline[]? Baselines, Decision[]? Decisions);

    /// <summary>
    /// A scenario position and the link it holds, or <see langword="null"/> when the position was freed.
    /// </summary>
    private sealed record ScenarioSlot(int Position, ScenarioLink? Link);
}
