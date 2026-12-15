using Epic.Backlog.Domain;
using Epic.Testing;

namespace Epic.Domain.Tests;

/// <summary>
/// Keeps scheduling, implementation and verified acceptance distinct.
/// </summary>
public sealed class BacklogTests
{
    private static readonly DateTimeOffset s_today = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);
    private static readonly Dictionary<string, string> s_catalogue = new() { ["R"] = "Keep the original file" };
    private static Plan Pilot => Plan.Empty with
    {
        Milestones = [new("m", "Pilot")],
        Gates = [new("g", "m", "Check", "Retain the export", [new("R", "Explicit", false, "Contract")])]
    };

    /// <summary>
    /// A later implementation report never replaces verification, and expired proof reopens the question.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-review")]
    public async Task Evidence_ExpiresAndStaysScopedToTheReviewedCriterion()
    {
        var proof = new Observation("a", "g", "Gate", "g", "Verification", "Verified", "Passed", "Run log", "Pilot", Expires: "2026-12-14");
        Plan plan = Pilot with
        {
            Evidence = [
            Pilot.Record(proof, s_catalogue, "reviewer", s_today),
            Pilot.Record(proof with { Id = "b", Stage = "Implementation", Result = "Implemented", Expires = null }, s_catalogue, "builder", s_today)
        ]
        };
        var current = new Assessment(plan, s_catalogue, s_today);
        Readiness gate = current.Evaluate().First();
        await Assert.That(gate.State).IsEqualTo("Ready");
        await Assert.That(current.Evaluate().Last().State).IsEqualTo("Blocked");
        Decision accepted = current.Decide("m", "g", "Accepted", "Tested", gate.Scope, "reviewer");
        Plan signed = plan with { Decisions = [accepted] };
        await Assert.That(new Assessment(signed, s_catalogue, s_today).Evaluate().Last().State).IsEqualTo("Ready");
        var expired = new Assessment(signed, s_catalogue, s_today.AddDays(1));
        await Assert.That(expired.Progress().First()).IsEqualTo(new Progress("g", "Gate", "g", "Implemented", "Stale"));
        await Assert.That(expired.Evaluate().Last().State).IsEqualTo("Blocked");
        Plan edited = signed with { Gates = [signed.Gates.Single() with { Criterion = "Also retain metadata" }] };
        await Assert.That(new Assessment(edited, s_catalogue, s_today).Progress().First().Verification).IsEqualTo("Stale");
        await Assert.That(() => expired.Decide("m", "g", "Accepted", "Old approval", gate.Scope, "reviewer")).ThrowsExactly<PlanningException>();
    }

    /// <summary>
    /// A reopened gate cannot restore an older milestone sign-off just by returning to the same status.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-review")]
    public async Task ReacceptingAnUnchangedGate_RequiresFreshMilestoneApproval()
    {
        Plan plan = Pilot with
        {
            Evidence = [Pilot.Record(new("pass", "g", "Gate", "g", "Verification",
            "Verified", "Passed", "Run log", "Pilot"), s_catalogue, "reviewer", s_today)]
        };
        void Decide(string? gate, string outcome)
        {
            var assessment = new Assessment(plan, s_catalogue, s_today);
            Readiness target = assessment.Evaluate().Single(row => row.GateId == gate);
            Decision decision = assessment.Decide("m", gate, outcome, "Reviewed", target.Scope, "owner");
            plan = plan with { Decisions = [.. plan.Decisions, decision] };
        }

        Decide("g", "Accepted");
        Decide(null, "Accepted");
        Decide("g", "Reopened");
        Decide("g", "Accepted");

        await Assert.That(new Assessment(plan, s_catalogue, s_today).Evaluate().Last().State).IsEqualTo("Review again");
    }

    /// <summary>
    /// A completed blocker can carry the only link to wording the reviewer agreed to.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    [EpicRequirement("backlog-review")]
    public async Task CompletedBlocker_RequiresReviewWhenWordingOrFieldBoundariesChange(bool changeWording)
    {
        var item = new BacklogItem("work", "Keep rows", State: "Completed", Description: "Export\nAll rows",
            Acceptance: "Valid dates", GateId: "g", MilestoneId: "m", Blocking: true, RequirementIds: ["R"]);
        Plan plan = Pilot with
        {
            Gates = [Pilot.Gates.Single() with { Requirements = [] }],
            Items = [item],
            Evidence = [Pilot.Record(new("pass", "g", "Gate", "g", "Verification",
                "Verified", "Passed", "Run log", "Pilot"), s_catalogue, "reviewer", s_today)]
        };
        foreach (string? gate in new string?[] { "g", null })
        {
            var assessment = new Assessment(plan, s_catalogue, s_today);
            Readiness target = assessment.Evaluate().Single(row => row.GateId == gate);
            Decision decision = assessment.Decide("m", gate, "Accepted", "Reviewed", target.Scope, "owner");
            plan = plan with { Decisions = [.. plan.Decisions, decision] };
        }

        var approved = new Assessment(plan, s_catalogue, s_today);
        await Assert.That(approved.Evaluate().All(row => row.State == "Accepted")).IsTrue();
        Baseline before = approved.Capture("m", "Approved", "owner");
        Assessment revised = changeWording
            ? new Assessment(plan, new Dictionary<string, string> { ["R"] = "Keep the original file and metadata" }, s_today)
            : new Assessment(plan with { Items = [item with { Description = "Export", Acceptance = "All rows\nValid dates" }] },
                s_catalogue, s_today);

        await Assert.That(revised.Capture("m", "Current", "owner").Scope.Last()).IsNotEqualTo(before.Scope.Last());
        await Assert.That(revised.Evaluate().Select(row => row.State))
            .IsEquivalentTo(new[] { "Review again", "Blocked" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// A test code recurring at different gates does not give the second occurrence a pass.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-review")]
    public async Task GateWaivers_AreExplicitAndDoNotVerifyOtherOccurrences()
    {
        Plan plan = Pilot with
        {
            Gates = [.. Pilot.Gates, new("h", "m", "Second", "Verify again")],
            Tests = [new("one", "g", "Export", "Valid", Code: "export"), new("two", "h", "Export", "Valid", Code: "export")]
        };
        plan = plan with
        {
            Evidence = [plan.Record(new("a", "g", "Test", "one", "Verification", "Verified", "Passed", "Run", "Test"),
            s_catalogue, "reviewer", s_today)]
        };
        var review = new Assessment(plan, s_catalogue, s_today);
        Readiness[] results = review.Evaluate();
        await Assert.That(review.Progress().Single(p => p.TargetId == "two").Verification).IsEqualTo("Open");
        await Assert.That(() => review.Decide("m", null, "Waived", "Skip", results.Last().Scope, "owner")).ThrowsExactly<PlanningException>();
        await Assert.That(() => review.Decide("m", "g", "Waived", "", results.First().Scope, "owner")).ThrowsExactly<PlanningException>();
        Decision waiver = review.Decide("m", "g", "Waived", "Exception accepted", results.First().Scope, "owner");
        var updated = new Assessment(plan with { Decisions = [waiver] }, s_catalogue, s_today);
        await Assert.That(updated.Evaluate().Select(r => r.State)).IsEquivalentTo(new[] { "Waived", "Blocked", "Blocked" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Rejects invalid commitments and accidental loss of test coverage.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-integrity")]
    public async Task Plan_RejectsCyclesOrphanedTestsAndPrematureCompletion()
    {
        Plan plan = Pilot with
        {
            Milestones = [.. Pilot.Milestones, new("next", "Next", DependsOn: ["m"])],
            Items = [new("a", "Prepare"), new("b", "Publish", DependsOn: ["a"])],
            Tests = [new("one", "g", "Export", "Valid", "R")]
        };
        await Assert.That(() => plan.Admit(new Milestone("m", "Pilot", DependsOn: ["next"]))).ThrowsExactly<PlanningException>();
        await Assert.That(() => plan.Admit(new BacklogItem("a", "Prepare", DependsOn: ["b"]), s_catalogue)).ThrowsExactly<PlanningException>();
        await Assert.That(() => plan.Admit(plan.Items.Last() with { State = "Completed" }, s_catalogue)).ThrowsExactly<PlanningException>();
        await Assert.That(() => plan.Admit(new BacklogItem("idea", "Idea", Blocking: true), s_catalogue)).ThrowsExactly<PlanningException>();
        await Assert.That(() => plan.Admit(plan.Gates.Single() with { Requirements = [] }, s_catalogue)).ThrowsExactly<PlanningException>();
        await Assert.That(() => plan.Admit(new Gate("extra", "m", "Other", "Proof", [new("R", "Explicit")]), s_catalogue)).ThrowsExactly<PlanningException>();
    }
}
