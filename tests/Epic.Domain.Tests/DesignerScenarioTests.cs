using Epic.Designer.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "designer-scenario-order")]
public sealed class DesignerScenarioTests
{
    private static readonly Guid s_workspace = Guid.NewGuid();
    private const string Domain = "DOM-1";

    private static ScenarioNarrative Narrative() => ScenarioNarrative.Admit("Sell energy", ["Has a client"], null, "Sales",
        "A request arrives", null, null, ["The client signs"], null, null, null, null);

    private static Scenario Placed(string id, int position, string? group = null, bool overview = false, string section = "Quotes",
        int sectionOrder = 3) => Scenario.Author(null, s_workspace, Domain, id, id, Narrative(),
            ScenarioPlacement.Admit(section, group, sectionOrder, position, overview), null);

    [Fact]
    public void Narrative_TrimsItsTextAndRequiresEveryEntry()
    {
        var narrative = ScenarioNarrative.Admit("  Sell energy ", [" Has a client "], null, " Sales ", " A request ",
            null, null, null, [new(" Stop ", " The offer stops ", null)], [new(" Which tariff ", " The offer ")], " Chapter 2 ", "  ");

        Assert.Equal("Sell energy", narrative.BusinessPurpose);
        Assert.Equal(["Has a client"], narrative.Preconditions);
        Assert.Empty(narrative.Assumptions);
        Assert.Equal(new ScenarioAlternative("Stop", "The offer stops", null), Assert.Single(narrative.AlternativeOutcomes));
        Assert.Equal(new ScenarioOpenQuestion("Which tariff", "The offer"), Assert.Single(narrative.OpenQuestions));
        Assert.Equal("Chapter 2", narrative.SourceSections);
        Assert.Null(narrative.ProcessDiagram);

        Assert.Throws<DefinitionRuleException>(() => ScenarioNarrative.Admit(" ", null, null, "Sales", "A request", null, null, null, null, null, null, null));
        Assert.Throws<DefinitionRuleException>(() => ScenarioNarrative.Admit("Sell", [" "], null, "Sales", "A request", null, null, null, null, null, null, null));
        Assert.Throws<DefinitionRuleException>(() => ScenarioNarrative.Admit("Sell", [null], null, "Sales", "A request", null, null, null, null, null, null, null));
        Assert.Throws<DefinitionRuleException>(() => ScenarioNarrative.Admit("Sell", null, null, "Sales", "A request", null, null, null, [null], null, null, null));
        Assert.Throws<DefinitionRuleException>(() => ScenarioNarrative.Admit("Sell", null, null, "Sales", "A request", null, null, null, null,
            [new("Which tariff", " ")], null, null));
        Assert.Throws<DefinitionRuleException>(() => ScenarioNarrative.Admit("Sell", Enumerable.Repeat("Fact", ScenarioNarrative.MaximumEntries + 1),
            null, "Sales", "A request", null, null, null, null, null, null, null));
    }

    [Fact]
    public void Placement_KeepsAGroupInANamedSectionAndFilesTheUnnamedSectionLast()
    {
        Assert.Equal(new ScenarioPlacement("Quotes", "Intake", 2, 1, true), ScenarioPlacement.Admit(" Quotes ", " Intake ", 2, 1, true));
        Assert.Equal(new ScenarioPlacement("", null, ScenarioPlacement.UnfiledSectionOrder, 4), ScenarioPlacement.Admit(" ", " ", 2, 4, false));

        Assert.Throws<DefinitionRuleException>(() => ScenarioPlacement.Admit("Quotes", null, -1, 0, false));
        Assert.Throws<DefinitionRuleException>(() => ScenarioPlacement.Admit("Quotes", null, 0, -1, false));
        Assert.Throws<DefinitionRuleException>(() => ScenarioPlacement.Admit("", "Intake", 0, 0, false));
        Assert.Throws<DefinitionRuleException>(() => ScenarioPlacement.Admit("Quotes", null, 0, 0, true));
    }

    [Fact]
    public void Author_StartsAtVersionZeroAndRevisesOnlyTheRetainedVersion()
    {
        var created = Scenario.Author(null, s_workspace, Domain, " sell ", " Sell ", Narrative(), null, null);
        Assert.Equal(("sell", "Sell", 0L), (created.Id, created.Title, created.Version));
        Assert.Throws<FlowConflictException>(() => Scenario.Author(null, s_workspace, Domain, "sell", "Sell", Narrative(), null, 0));
        Assert.Throws<DefinitionRuleException>(() => Scenario.Author(null, s_workspace, Domain, " ", "Sell", Narrative(), null, null));
        Assert.Throws<DefinitionRuleException>(() => Scenario.Author(null, s_workspace, Domain, "sell", " ", Narrative(), null, null));

        Scenario withFlow = created with { ProcessFlowId = Guid.NewGuid() };
        var revised = Scenario.Author(withFlow, Guid.NewGuid(), "DOM-2", "other", "Sell energy", Narrative(), ScenarioPlacement.Unfiled, 0);
        Assert.Equal((s_workspace, Domain, "sell", "Sell energy", 1L), (revised.WorkspaceId, revised.DomainId, revised.Id, revised.Title, revised.Version));
        Assert.Equal(withFlow.ProcessFlowId, revised.ProcessFlowId);
        Assert.Throws<FlowConflictException>(() => Scenario.Author(revised, s_workspace, Domain, "sell", "Sell", Narrative(), null, 0));
        Assert.Throws<FlowConflictException>(() => Scenario.Author(revised, s_workspace, Domain, "sell", "Sell", Narrative(), null, null));
    }

    [Fact]
    public void Flow_IsStartedOnceAndAssignedOnlyToARootOfTheSameDomain()
    {
        var scenario = Scenario.Author(null, s_workspace, Domain, "sell", "Sell", Narrative(), null, null);
        var flowId = Guid.NewGuid();

        (Scenario started, ProcessFlow root) = scenario.StartFlow(flowId);
        Assert.Equal((flowId, 0L), (started.ProcessFlowId!.Value, started.Version));
        Assert.Equal(new ProcessFlow(s_workspace, Domain, flowId, "Sell", null, null, 0), root);
        Assert.Throws<FlowConflictException>(() => started.StartFlow(Guid.NewGuid()));
        Assert.Throws<DefinitionRuleException>(() => scenario.StartFlow(Guid.Empty));

        ProcessFlow child = root with { Id = Guid.NewGuid(), ParentFlowId = root.Id, Position = 0 };
        Assert.Throws<FlowConflictException>(() => scenario.AssignFlow(root.Id, root, 1));
        Assert.Throws<DefinitionRuleException>(() => scenario.AssignFlow(child.Id, child, 0));
        Assert.Throws<DefinitionRuleException>(() => scenario.AssignFlow(root.Id, null, 0));
        Assert.Throws<DefinitionRuleException>(() => scenario.AssignFlow(root.Id, root with { DomainId = "DOM-2" }, 0));
        Assert.Throws<DefinitionRuleException>(() => scenario.AssignFlow(Guid.NewGuid(), root, 0));

        Scenario assigned = scenario.AssignFlow(root.Id, root, 0);
        Assert.Equal((root.Id, 1L), (assigned.ProcessFlowId!.Value, assigned.Version));
        Scenario cleared = assigned.AssignFlow(null, null, 1);
        Assert.Null(cleared.ProcessFlowId);
        Assert.Equal(2, cleared.Version);
    }

    [Fact]
    public void Section_AdmitsAJoinerAtItsOrderAtAFreePositionWithoutSplittingAGroup()
    {
        Scenario[] retained = [Placed("first", 0), Placed("second", 1, "Intake", overview: true), Placed("third", 2, "Intake"), Placed("fourth", 3)];
        var section = new ScenarioSection("Quotes", retained);

        section.Admit(Placed("fifth", 4), null);
        section.Admit(Placed("member", 5, "Checks"), null);
        Assert.Throws<DefinitionRuleException>(() => section.Admit(Placed("ordered", 4, sectionOrder: 0), null));
        Assert.Throws<DefinitionRuleException>(() => section.Admit(Placed("taken", 2), null));
        Assert.Throws<DefinitionRuleException>(() => section.Admit(Placed("split", 4, "Intake"), null));
        Assert.Throws<DefinitionRuleException>(() => section.Admit(Placed("elsewhere", 4, section: "Returns"), null));
        Assert.Throws<FlowConflictException>(() => section.Admit(Placed("overview", 4, "Intake", overview: true), null));

        // A scenario that keeps its placement is not checked against the others, so retained disorder never blocks an edit.
        var disordered = new ScenarioSection("Quotes", [.. retained, Placed("late", 7, "Intake")]);
        disordered.Admit(retained[0] with { Title = "Renamed" }, retained[0]);
        Assert.Throws<DefinitionRuleException>(() => disordered.Admit(retained[0] with { Placement = retained[0].Placement! with { Position = 9 } }, retained[0]));

        new ScenarioSection("Returns", []).Admit(Placed("opening", 7, section: "Returns", sectionOrder: 0), null);
        Assert.Throws<DefinitionRuleException>(() => new ScenarioSection("Quotes", [Placed("other", 0, section: "Returns")]));
    }

    [Fact]
    public void Reorder_NumbersTheWholeSectionAndAdvancesOnlyTheScenariosThatMoved()
    {
        Scenario[] retained = [Placed("first", 0), Placed("second", 1, "Intake"), Placed("third", 2, "Intake"), Placed("fourth", 3)];
        var section = new ScenarioSection("Quotes", retained);

        Scenario[] ordered = [.. section.Reorder([new("fourth", 0), new("second", 0), new("third", 0), new("first", 0)])];
        Assert.Equal(["fourth", "second", "third", "first"], ordered.Select(item => item.Id));
        Assert.Equal([0, 1, 2, 3], ordered.Select(item => item.Placement!.Position));
        Assert.Equal([1L, 0L, 0L, 1L], ordered.Select(item => item.Version));
        Assert.Same(retained[1], ordered[1]);

        Assert.Throws<DefinitionRuleException>(() => section.Reorder([new("second", 0), new("first", 0), new("third", 0), new("fourth", 0)]));
        Assert.Throws<DefinitionRuleException>(() => section.Reorder([new(" ", 0), new("second", 0), new("third", 0), new("fourth", 0)]));
        Assert.Throws<FlowConflictException>(() => section.Reorder([new("first", 0), new("second", 0), new("third", 0)]));
        Assert.Throws<FlowConflictException>(() => section.Reorder([new("first", 0), new("first", 0), new("third", 0), new("fourth", 0)]));
        Assert.Throws<FlowConflictException>(() => section.Reorder([new("first", 1), new("second", 0), new("third", 0), new("fourth", 0)]));
    }

    [Fact]
    public void Reorder_FilesAScenarioWithoutAPlacementInTheUnnamedSection()
    {
        var loose = Scenario.Author(null, s_workspace, Domain, "loose", "Loose", Narrative(), null, null);
        Scenario filed = Placed("filed", 0, section: "");

        Scenario[] ordered = [.. new ScenarioSection("", [loose, filed]).Reorder([new("loose", 0), new("filed", 0)])];

        Assert.Equal(ScenarioPlacement.Unfiled, ordered[0].Placement);
        Assert.Equal(1, ordered[0].Version);
        Assert.Equal(ScenarioPlacement.Unfiled with { Position = 1 }, ordered[1].Placement);
    }
}
