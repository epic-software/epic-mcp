using System.Globalization;
using static Epic.Backlog.Domain.Planning;

namespace Epic.Backlog.Domain;

/// <summary>
/// Distinguishes the newest observation per stage from the business decision.
/// </summary>
public sealed record Progress(string GateId, string Target, string TargetId, string Implementation, string Verification);

/// <summary>
/// Explains why a gate or milestone is waiting. The scope token protects a decision made after reading it.
/// </summary>
public sealed record Readiness(string MilestoneId, string? GateId, string State, string[] Blockers, string Scope);

/// <summary>
/// Evaluates the plan at a point in time against one version of the shared catalogue.
/// </summary>
public sealed class Assessment(Plan plan, IReadOnlyDictionary<string, string> catalogue, DateTimeOffset now)
{
    private readonly Dictionary<(string Gate, string Target, string Id, string Stage), Evidence> _latest =
        plan.Evidence.GroupBy(e => (e.Observation.GateId, e.Observation.Target, e.Observation.TargetId, e.Observation.Stage))
            .ToDictionary(g => g.Key, g => g.Last());
    private readonly Dictionary<string, Readiness> _milestones = new(StringComparer.Ordinal);

    /// <summary>
    /// Supporting requirements and tests each have a result per gate. No implicit pass propagates across scopes.
    /// </summary>
    public Progress[] Progress()
    {
        var items = new List<Progress>();
        foreach (Gate gate in plan.Gates)
        {
            items.Add(Result(gate.Id, "Gate", gate.Id));
            items.AddRange((gate.Requirements ?? []).Select(m => Result(gate.Id, "Requirement", m.RequirementId)));
            items.AddRange(plan.Tests.Where(t => t.GateId == gate.Id).Select(t => Result(gate.Id, "Test", t.Id)));
        }

        return [.. items];
    }

    private Progress Result(string gate, string target, string id) =>
        new(gate, target, id, Status(gate, target, id, "Implementation"), Status(gate, target, id, "Verification"));

    private string Status(string gate, string target, string id, string stage)
    {
        if (!_latest.TryGetValue((gate, target, id, stage), out Evidence? evidence))
        {
            return stage == "Implementation" ? "Unknown" : "Open";
        }

        Observation record = evidence.Observation;
        return Date(record.Expires) < DateOnly.FromDateTime(now.UtcDateTime) || plan.EvidenceScope(record, catalogue) != evidence.Scope
            ? "Stale" : record.Result;
    }

    /// <summary>
    /// Includes pending approvals, missing proof and unfinished blocking work in the explanation.
    /// </summary>
    public Readiness[] Evaluate() =>
        [.. plan.Gates.Select(GateResult), .. plan.Milestones.Select(MilestoneResult)];

    private Readiness GateResult(Gate gate)
    {
        List<string> blockers = [];
        List<Obligation> terms = GateTerms(gate);
        Check("Gate", gate.Id, gate.Title, true);
        foreach (RequirementMapping mapping in gate.Requirements ?? [])
        {
            Check("Requirement", mapping.RequirementId, mapping.RequirementId, mapping.Required);
        }

        foreach (AcceptanceTest test in plan.Tests.Where(t => t.GateId == gate.Id))
        {
            Check("Test", test.Id, test.Title, test.Required);
        }

        CheckWork(gate.MilestoneId, gate.Id, terms, blockers);
        return Outcome(gate.MilestoneId, gate.Id, terms, blockers);

        void Check(string kind, string id, string label, bool required)
        {
            if (!required)
            {
                return;
            }

            string status = Status(gate.Id, kind, id, "Verification");
            _latest.TryGetValue((gate.Id, kind, id, "Verification"), out Evidence? proof);
            terms.Add(new("Proof/" + kind + "/" + id, status + "/" + proof?.Observation.Id));
            if (status != "Verified")
            {
                blockers.Add(label + " · " + status);
            }
        }
    }

    private Readiness MilestoneResult(Milestone milestone)
    {
        if (_milestones.TryGetValue(milestone.Id, out Readiness? known))
        {
            return known;
        }

        List<string> blockers = [];
        List<Obligation> terms = Scope(milestone);
        Gate[] gates = [.. plan.Gates.Where(g => g.MilestoneId == milestone.Id && g.Required)];
        if (gates.Length == 0)
        {
            blockers.Add("Define at least one required gate.");
        }

        foreach (Gate gate in gates)
        {
            Include(GateResult(gate), gate.Title, "GateReview/" + gate.Id);
        }

        foreach (string id in milestone.DependsOn ?? [])
        {
            Milestone dependency = plan.FindMilestone(id);
            Include(MilestoneResult(dependency), dependency.Title, "Dependency/" + id);
        }

        CheckWork(milestone.Id, null, terms, blockers);
        return _milestones[milestone.Id] = Outcome(milestone.Id, null, terms, blockers);

        void Include(Readiness result, string title, string key)
        {
            // Reopening and accepting the same terms is a new judgement. Earlier sign-off must stay historical.
            int reviews = plan.Decisions.Count(d => d.MilestoneId == result.MilestoneId && d.GateId == result.GateId);
            terms.Add(new(key, result.State + "/" + result.Scope + "/" + reviews.ToString(CultureInfo.InvariantCulture)));
            if (result.State is not ("Accepted" or "Waived"))
            {
                blockers.Add(title + " · " + result.State);
            }
        }
    }

    private void CheckWork(string milestone, string? gate, List<Obligation> terms, List<string> blockers)
    {
        foreach (BacklogItem item in plan.Items.Where(i => i.MilestoneId == milestone && i.GateId == gate && i.Blocking))
        {
            if (gate is not null)
            {
                // Milestone scope already includes the agreed work. A gate reviews only its own blockers.
                terms.Add(WorkTerms(item));
            }

            terms.Add(new("Blocker/" + item.Id, item.State));
            if (item.State != "Completed")
            {
                blockers.Add(item.Title + " · " + item.State);
            }
        }
    }

    private Readiness Outcome(string milestone, string? gate, List<Obligation> terms, List<string> blockers)
    {
        string scope = Fingerprint(terms);
        Decision? last = plan.Decisions.LastOrDefault(d => d.MilestoneId == milestone && d.GateId == gate);
        string state = blockers.Count == 0 ? "Ready" : "Blocked";
        if (last is not null && last.Outcome != "Reopened")
        {
            state = last.Scope == scope ? last.Outcome : blockers.Count == 0 ? "Review again" : "Blocked";
        }

        return new(milestone, gate, state, [.. blockers], scope);
    }

    /// <summary>
    /// Waivers must be attributable and cannot bypass all controls by waiving an entire milestone.
    /// </summary>
    public Decision Decide(string milestoneId, string? gateId, string outcome, string reason, string expectedScope, string actor)
    {
        Choice(outcome, "Accepted", "Rejected", "Waived", "Reopened");
        Readiness current = gateId is null ? MilestoneResult(plan.FindMilestone(milestoneId)) : GateResult(plan.FindGate(gateId));
        if (current.MilestoneId != milestoneId || current.Scope != expectedScope)
        {
            throw new PlanningException("The scope changed. Review the current assessment first.");
        }

        if (outcome == "Accepted" && current.Blockers.Length > 0 || outcome == "Waived" && gateId is null)
        {
            throw new PlanningException("Resolve the blockers or explicitly waive an individual gate.");
        }

        return new(milestoneId, gateId, outcome, Text(reason, "Decision reason"), current.Scope, actor, now);
    }

    /// <summary>
    /// Retains a reviewable baseline of the scope, without embedding a mutable status report in it.
    /// </summary>
    public Baseline Capture(string milestoneId, string name, string actor) =>
        new(milestoneId, Text(name, "Baseline name", 200), [.. Scope(plan.FindMilestone(milestoneId))], actor, now);

    private List<Obligation> Scope(Milestone milestone)
    {
        string milestoneId = milestone.Id;
        List<Obligation> terms = MilestoneTerms(milestone);
        foreach (Gate gate in plan.Gates.Where(g => g.MilestoneId == milestoneId))
        {
            terms.AddRange(GateTerms(gate));
        }

        foreach (BacklogItem item in plan.Items.Where(i => i.MilestoneId == milestoneId && i.State is "Planned" or "In progress" or "Completed"))
        {
            terms.Add(WorkTerms(item));
        }

        return terms;
    }

    // Only field names start at the margin. A line in authored text can never become another field.
    private static string Terms(params (string Name, string? Value)[] fields) =>
        string.Join("\n", fields.Where(field => field.Value is not null)
            .Select(field => field.Name + ": " + field.Value!.Replace("\n", "\n  ", StringComparison.Ordinal)));

    private Obligation WorkTerms(BacklogItem item) =>
        new("Work/" + item.Id, Terms([
            ("Title", item.Title), ("Description", item.Description), ("Acceptance", item.Acceptance),
            ("Gate", item.GateId), ("Blocking", item.Blocking.ToString()),
            .. (item.RequirementIds ?? []).SelectMany(id => new (string, string?)[]
            {
                ("Requirement", id), ("Wording", Plan.Wording(id, catalogue))
            })
        ]));

    private static List<Obligation> MilestoneTerms(Milestone milestone) =>
        [new("Milestone/" + milestone.Id, Terms([
            ("Title", milestone.Title), ("Outcome", milestone.Outcome), ("Due", milestone.Due),
            .. (milestone.DependsOn ?? []).Select(id => ("Depends on", (string?)id))
        ]))];

    private List<Obligation> GateTerms(Gate gate)
    {
        List<Obligation> terms = [new("Gate/" + gate.Id, Terms(
            ("Title", gate.Title), ("Criterion", gate.Criterion), ("Required", gate.Required.ToString())))];
        foreach (RequirementMapping link in gate.Requirements ?? [])
        {
            terms.Add(new($"Requirement/{gate.Id.Length}/{gate.Id}/{link.RequirementId}", Terms(
                ("Wording", Plan.Wording(link.RequirementId, catalogue)), ("Basis", link.Basis),
                ("Required", link.Required.ToString()), ("Source", link.Source), ("Rationale", link.Rationale))));
        }

        foreach (AcceptanceTest test in plan.Tests.Where(t => t.GateId == gate.Id))
        {
            terms.Add(new("Test/" + test.Id, Terms(("Gate", test.GateId), ("Title", test.Title), ("Code", test.Code),
                ("Criterion", test.Criterion), ("Requirement", test.RequirementId), ("Required", test.Required.ToString()))));
        }

        return terms;
    }
}
