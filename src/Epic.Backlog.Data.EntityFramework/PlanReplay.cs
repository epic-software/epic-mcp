using System.Text.Json;
using Epic.Backlog.Domain;

namespace Epic.Backlog.Data.EntityFramework;

/// <summary>
/// Applies revisions in sequence order. A replay resumed from a saved state lists the plan exactly as a replay from the start.
/// </summary>
internal sealed class PlanReplay
{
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

    /// <summary>
    /// The sequence of the last applied revision.
    /// </summary>
    public long Revision { get; private set; }

    /// <summary>
    /// Continues after the revision at which <paramref name="payload"/> was saved.
    /// </summary>
    public static PlanReplay Resume(long sequence, string payload)
    {
        if (JsonSerializer.Deserialize<State>(payload, JsonSerializerOptions.Web) is not
            {
                Milestones: { } milestones, Gates: { } gates, Tests: { } tests, Items: { } items, Scenarios: { } scenarios,
                FreeScenarioSlots: { } free, Evidence: { } evidence, Baselines: { } baselines, Decisions: { } decisions
            })
        {
            throw new BacklogStorageException("The planning history contains an unreadable snapshot.");
        }

        var replay = new PlanReplay { Revision = sequence };
        foreach (Milestone milestone in milestones)
        {
            replay._milestones.Add(milestone.Id, milestone);
        }

        foreach (Gate gate in gates)
        {
            replay._gates.Add(gate.Id, gate);
        }

        foreach (AcceptanceTest test in tests)
        {
            replay._tests.Add(test.Id, test);
        }

        foreach (BacklogItem item in items)
        {
            replay._items.Add(item.Id, item);
        }

        replay._scenarios.AddRange(scenarios);
        for (int slot = 0; slot < scenarios.Length; slot++)
        {
            if (scenarios[slot] is { } link)
            {
                replay._scenarioSlots.Add((link.RequirementId, link.DomainId, link.ScenarioId), slot);
            }
        }

        replay._freeScenarioSlots.AddRange(free);
        replay._evidence.AddRange(evidence);
        replay._baselines.AddRange(baselines);
        replay._decisions.AddRange(decisions);
        return replay;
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
            case { Milestone: { } milestone }: _milestones[milestone.Id] = milestone; break;
            case { Gate: { } gate }: _gates[gate.Id] = gate; break;
            case { Test: { } test }: _tests[test.Id] = test; break;
            case { Item: { } item }: _items[item.Id] = item; break;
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
    /// Serializes the state, including the positions that later scenario links will take.
    /// </summary>
    public string Save() => JsonSerializer.Serialize(new State([.. _milestones.Values], [.. _gates.Values], [.. _tests.Values],
        [.. _items.Values], [.. _scenarios], [.. _freeScenarioSlots], [.. _evidence], [.. _baselines], [.. _decisions]),
        JsonSerializerOptions.Web);

    /// <summary>
    /// Keeps the order a dictionary gave scenario links before snapshots existed: a new link takes the most recently freed position.
    /// </summary>
    private void Link(ScenarioLink link)
    {
        (string, string, string) key = (link.RequirementId, link.DomainId, link.ScenarioId);
        if (!link.Linked)
        {
            if (_scenarioSlots.Remove(key, out int removed))
            {
                _scenarios[removed] = null;
                _freeScenarioSlots.Add(removed);
            }

            return;
        }

        if (_scenarioSlots.TryGetValue(key, out int existing))
        {
            _scenarios[existing] = link;
            return;
        }

        int slot;
        if (_freeScenarioSlots.Count > 0)
        {
            slot = _freeScenarioSlots[^1];
            _freeScenarioSlots.RemoveAt(_freeScenarioSlots.Count - 1);
            _scenarios[slot] = link;
        }
        else
        {
            slot = _scenarios.Count;
            _scenarios.Add(link);
        }

        _scenarioSlots.Add(key, slot);
    }

    private sealed record State(Milestone[] Milestones, Gate[] Gates, AcceptanceTest[] Tests, BacklogItem[] Items,
        ScenarioLink?[] Scenarios, int[] FreeScenarioSlots, Evidence[] Evidence, Baseline[] Baselines, Decision[] Decisions);
}
