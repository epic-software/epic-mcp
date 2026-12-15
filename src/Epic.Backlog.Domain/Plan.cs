using static Epic.Backlog.Domain.Planning;

namespace Epic.Backlog.Domain;

/// <summary>
/// A workspace snapshot used to admit cross-aggregate references. An edit replaces only the named record.
/// </summary>
public sealed record Plan(long Revision, Milestone[] Milestones, Gate[] Gates, AcceptanceTest[] Tests,
    BacklogItem[] Items, ScenarioLink[] Scenarios, Evidence[] Evidence, Baseline[] Baselines, Decision[] Decisions)
{
    /// <summary>
    /// Starts a plan without manufacturing a first milestone.
    /// </summary>
    public static Plan Empty { get; } = new(0, [], [], [], [], [], [], [], []);

    /// <summary>
    /// Rejects references outside the active plan.
    /// </summary>
    public Gate FindGate(string id) => Gates.SingleOrDefault(g => g.Id == id)
        ?? throw new PlanningException("Select a gate in this workspace.");

    /// <summary>
    /// Resolves the release to which a change will apply.
    /// </summary>
    public Milestone FindMilestone(string id) => Milestones.SingleOrDefault(m => m.Id == id)
        ?? throw new PlanningException("Select a milestone in this workspace.");

    /// <summary>
    /// Prevents circular release sequencing.
    /// </summary>
    public Milestone Admit(Milestone value)
    {
        Id(value.Id);
        Date(value.Due);
        ValidateDependencies(value.Id, value.DependsOn, Milestones.ToDictionary(m => m.Id, m => m.DependsOn ?? []));
        return value with
        {
            Title = Text(value.Title, "Title", 300),
            Outcome = Optional(value.Outcome),
            Owner = Optional(value.Owner, 200),
            Due = Optional(value.Due)
        };
    }

    /// <summary>
    /// A gate cannot move its recorded results into another milestone or orphan a scheduled test.
    /// </summary>
    public Gate Admit(Gate value, IReadOnlyDictionary<string, string> catalogue)
    {
        Id(value.Id);
        FindMilestone(value.MilestoneId);
        if (Gates.Any(g => g.Id == value.Id && g.MilestoneId != value.MilestoneId))
        {
            throw new PlanningException("Create a new gate for a different milestone.");
        }

        RequirementMapping[] mappings = value.Requirements ?? [];
        if (mappings.Any(m => m is null))
        {
            throw new PlanningException("A requirement mapping cannot be empty.");
        }

        string[] ids = References([.. mappings.Select(m => m.RequirementId)], catalogue.Keys);
        if (Tests.Any(t => t.GateId == value.Id && t.RequirementId is not null && !ids.Contains(t.RequirementId)))
        {
            throw new PlanningException("Reassign the acceptance test before removing its requirement.");
        }

        foreach (RequirementMapping mapping in mappings)
        {
            Choice(mapping.Basis, "Explicit", "Team mapping", "Derived", "Assumption", "Proposed");
            Optional(mapping.Source);
            Optional(mapping.Rationale);
            if (mapping.Basis == "Explicit")
            {
                Text(mapping.Source, "Source for the explicit mapping");
            }
            else
            {
                Text(mapping.Rationale, "Mapping rationale");
            }
        }

        return value with
        {
            Title = Text(value.Title, "Gate title", 300),
            Criterion = Text(value.Criterion, "Gate criterion"),
            Owner = Optional(value.Owner, 200),
            Requirements = mappings
        };
    }

    /// <summary>
    /// Keeps one test occurrence on its own gate and optionally binds it to a supporting requirement.
    /// </summary>
    public AcceptanceTest Admit(AcceptanceTest test)
    {
        Id(test.Id);
        Gate gate = FindGate(test.GateId);
        if (Tests.Any(t => t.Id == test.Id && t.GateId != test.GateId) ||
            test.RequirementId is not null && !(gate.Requirements ?? []).Any(r => r.RequirementId == test.RequirementId))
        {
            throw new PlanningException("Keep the scheduled test on its gate and choose a requirement of that gate.");
        }

        return test with
        {
            Title = Text(test.Title, "Test title", 300),
            Criterion = Text(test.Criterion, "Pass criterion"),
            Code = Optional(test.Code, 200)
        };
    }

    /// <summary>
    /// A blocker belongs to a concrete delivery scope. A proposal alone has no effect on a release.
    /// </summary>
    public BacklogItem Admit(BacklogItem item, IReadOnlyDictionary<string, string> catalogue)
    {
        Id(item.Id);
        Choice(item.Kind, "Proposal", "Work", "Action", "Question", "Commitment", "Finding");
        Choice(item.State, "Proposed", "Considering", "Planned", "In progress", "Completed", "Deferred", "Rejected", "Superseded");
        Choice(item.Priority, "Low", "Normal", "High", "Critical");
        Date(item.Due);
        if (item.MilestoneId is not null)
        {
            FindMilestone(item.MilestoneId);
        }

        if (item.GateId is not null && FindGate(item.GateId).MilestoneId != item.MilestoneId ||
            item.Blocking && (item.MilestoneId is null || item.State is not ("Planned" or "In progress" or "Completed")))
        {
            throw new PlanningException("Select the matching milestone and commit the work before making it a blocker.");
        }

        if ((item.State == "Superseded") != (item.SupersededBy is not null))
        {
            throw new PlanningException("A superseded item must name its replacement.");
        }

        ValidateDependencies(item.Id, Dependencies(item), Items.ToDictionary(i => i.Id, Dependencies));
        if (item.State == "Completed" && Items.Any(i => (item.DependsOn ?? []).Contains(i.Id) && i.State != "Completed"))
        {
            throw new PlanningException("Complete the dependencies first.");
        }

        if (item.State != "Completed" && Items.Any(i => i.State == "Completed" && (i.DependsOn ?? []).Contains(item.Id)))
        {
            throw new PlanningException("Reopen dependent work first.");
        }

        return item with
        {
            Title = Text(item.Title, "Item title", 300),
            Owner = Optional(item.Owner, 200),
            Description = Optional(item.Description),
            Source = Optional(item.Source),
            Due = Optional(item.Due),
            Prerequisite = Optional(item.Prerequisite),
            Acceptance = Optional(item.Acceptance),
            RequirementIds = References(item.RequirementIds, catalogue.Keys)
        };
    }

    private static string[] Dependencies(BacklogItem item) => item.SupersededBy is null ? item.DependsOn ?? [] :
        [.. item.DependsOn ?? [], item.SupersededBy];

    /// <summary>
    /// Records a new assessment instead of overwriting history.
    /// </summary>
    public Evidence Record(Observation value, IReadOnlyDictionary<string, string> catalogue, string actor, DateTimeOffset now)
    {
        Id(value.Id);
        Id(value.TargetId);
        if (Evidence.Any(e => e.Observation.Id == value.Id))
        {
            throw new PlanningException("This evidence ID is already recorded.");
        }

        Choice(value.Stage, "Implementation", "Verification");
        if (value.Stage == "Implementation")
        {
            Choice(value.Result, "Implemented", "Partial", "Absent");
        }
        else
        {
            Choice(value.Result, "Verified", "Partial", "Failed", "Open");
        }

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        DateOnly observed = Date(value.ObservedOn) ?? today;
        if (observed > today || Date(value.Expires) < observed)
        {
            throw new PlanningException("Check the observation and expiry dates.");
        }

        Observation admitted = value with
        {
            Source = Text(value.Source, "Evidence source"),
            Summary = Text(value.Summary, "Evidence summary"),
            Environment = Text(value.Environment, "Environment", 200),
            Revision = Optional(value.Revision, 200),
            Expires = Optional(value.Expires),
            ObservedOn = Optional(value.ObservedOn)
        };
        return new(admitted, EvidenceScope(admitted, catalogue), actor, now);
    }

    internal string EvidenceScope(Observation value, IReadOnlyDictionary<string, string> catalogue)
    {
        Gate gate = FindGate(value.GateId);
        AcceptanceTest? test = Tests.FirstOrDefault(t => t.Id == value.TargetId && t.GateId == gate.Id);
        List<Obligation> terms = [new("Gate", gate.Criterion)];
        switch (value.Target)
        {
            case "Gate" when value.TargetId == gate.Id:
                break;
            case "Requirement" when (gate.Requirements ?? []).Any(r => r.RequirementId == value.TargetId):
                terms.Add(new(value.TargetId, Wording(value.TargetId, catalogue)));
                break;
            case "Test" when test is not null:
                terms.Add(new("Test", test.Criterion));
                if (test.RequirementId is { } requirementId)
                {
                    terms.Add(new(requirementId, Wording(requirementId, catalogue)));
                }
                break;
            default:
                throw new PlanningException("Choose a gate, linked requirement or scheduled test on this gate.");
        }

        return Fingerprint(terms);
    }

    internal static string Wording(string id, IReadOnlyDictionary<string, string> catalogue) =>
        catalogue.TryGetValue(id, out string? text) ? text : throw new PlanningException("The requirement is unavailable.");
}
