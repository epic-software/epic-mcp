using Epic.Designer.Domain;

namespace Epic.Domain.Tests;

[Property("Requirement", "designer-scenario-order")]
public sealed class DesignerScenarioTests
{
    private static ScenarioNarrative Sut => Narrative();

    private static readonly Guid s_workspace = Guid.NewGuid();
    private const string Domain = "DOM-1";

    private static ScenarioNarrative Narrative() => ScenarioNarrative.Admit("Sell energy", ["Has a client"], null, "Sales",
        "A request arrives", null, null, ["The client signs"], null, null, null, null);

    private static Scenario Placed(string id, int position, string? group = null, bool overview = false, string section = "Quotes",
        int sectionOrder = 3) => Scenario.Author(null, s_workspace, Domain, id, id, Sut,
            ScenarioPlacement.Admit(section, group, sectionOrder, position, overview), null);

    [Test]
    public async Task Narrative_TrimsItsTextAndRequiresEveryEntry()
    {
        // Arrange

        // Act
        var narrative = ScenarioNarrative.Admit("  Sell energy ", [" Has a client "], null, " Sales ", " A request ",
            null, null, null, [new(" Stop ", " The offer stops ", null)], [new(" Which tariff ", " The offer ")], " Chapter 2 ", "  ");

        // Assert
        await Assert.That(narrative.BusinessPurpose).IsEqualTo("Sell energy");
        await Assert.That(narrative.Preconditions).IsEquivalentTo(["Has a client"], CollectionOrdering.Matching);
        await Assert.That(narrative.Assumptions).IsEmpty();
        await Assert.That(narrative.AlternativeOutcomes.Single()).IsEqualTo(new ScenarioAlternative("Stop", "The offer stops", null));
        await Assert.That(narrative.OpenQuestions.Single()).IsEqualTo(new ScenarioOpenQuestion("Which tariff", "The offer"));
        await Assert.That(narrative.SourceSections).IsEqualTo("Chapter 2");
        await Assert.That(narrative.ProcessDiagram).IsNull();

        await Assert.That(() => ScenarioNarrative.Admit(" ", null, null, "Sales", "A request", null, null, null, null, null, null, null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ScenarioNarrative.Admit("Sell", [" "], null, "Sales", "A request", null, null, null, null, null, null, null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ScenarioNarrative.Admit("Sell", [null], null, "Sales", "A request", null, null, null, null, null, null, null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ScenarioNarrative.Admit("Sell", null, null, "Sales", "A request", null, null, null, [null], null, null, null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ScenarioNarrative.Admit("Sell", null, null, "Sales", "A request", null, null, null, null,
            [new("Which tariff", " ")], null, null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ScenarioNarrative.Admit("Sell", Enumerable.Repeat("Fact", ScenarioNarrative.MaximumEntries + 1),
            null, "Sales", "A request", null, null, null, null, null, null, null)).ThrowsExactly<DefinitionRuleException>();
    }

    [Test]
    public async Task Placement_KeepsAGroupInANamedSectionAndFilesTheUnnamedSectionLast()
    {
        // Arrange

        // Act
        var actual = ScenarioPlacement.Admit(" Quotes ", " Intake ", 2, 1, true);

        // Assert
        await Assert.That(actual).IsEqualTo(new ScenarioPlacement("Quotes", "Intake", 2, 1, true));
        await Assert.That(ScenarioPlacement.Admit(" ", " ", 2, 4, false)).IsEqualTo(new ScenarioPlacement("", null, ScenarioPlacement.UnfiledSectionOrder, 4));

        await Assert.That(() => ScenarioPlacement.Admit("Quotes", null, -1, 0, false)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ScenarioPlacement.Admit("Quotes", null, 0, -1, false)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ScenarioPlacement.Admit("", "Intake", 0, 0, false)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ScenarioPlacement.Admit("Quotes", null, 0, 0, true)).ThrowsExactly<DefinitionRuleException>();
    }

    [Test]
    public async Task Author_StartsAtVersionZeroAndRevisesOnlyTheRetainedVersion()
    {
        // Arrange

        // Act
        var created = Scenario.Author(null, s_workspace, Domain, " sell ", " Sell ", Sut, null, null);

        // Assert
        await Assert.That((created.Id, created.Title, created.Version)).IsEqualTo(("sell", "Sell", 0L));
        await Assert.That(() => Scenario.Author(null, s_workspace, Domain, "sell", "Sell", Sut, null, 0)).ThrowsExactly<FlowConflictException>();
        await Assert.That(() => Scenario.Author(null, s_workspace, Domain, " ", "Sell", Sut, null, null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Scenario.Author(null, s_workspace, Domain, "sell", " ", Sut, null, null)).ThrowsExactly<DefinitionRuleException>();

        Scenario withFlow = created with { ProcessFlowId = Guid.NewGuid() };
        var revised = Scenario.Author(withFlow, Guid.NewGuid(), "DOM-2", "other", "Sell energy", Sut, ScenarioPlacement.Unfiled, 0);
        await Assert.That((revised.WorkspaceId, revised.DomainId, revised.Id, revised.Title, revised.Version)).IsEqualTo((s_workspace, Domain, "sell", "Sell energy", 1L));
        await Assert.That(revised.ProcessFlowId).IsEqualTo(withFlow.ProcessFlowId);
        await Assert.That(() => Scenario.Author(revised, s_workspace, Domain, "sell", "Sell", Sut, null, 0)).ThrowsExactly<FlowConflictException>();
        await Assert.That(() => Scenario.Author(revised, s_workspace, Domain, "sell", "Sell", Sut, null, null)).ThrowsExactly<FlowConflictException>();
    }

    [Test]
    public async Task Flow_IsStartedOnceAndAssignedOnlyToARootOfTheSameDomain()
    {
        // Arrange
        var scenario = Scenario.Author(null, s_workspace, Domain, "sell", "Sell", Sut, null, null);
        var flowId = Guid.NewGuid();

        // Act
        (Scenario started, ProcessFlow root) = scenario.StartFlow(flowId);

        // Assert
        await Assert.That((started.ProcessFlowId!.Value, started.Version)).IsEqualTo((flowId, 0L));
        await Assert.That(root).IsEqualTo(new ProcessFlow(s_workspace, Domain, flowId, "Sell", null, null, 0));
        await Assert.That(() => started.StartFlow(Guid.NewGuid())).ThrowsExactly<FlowConflictException>();
        await Assert.That(() => scenario.StartFlow(Guid.Empty)).ThrowsExactly<DefinitionRuleException>();

        ProcessFlow child = root with { Id = Guid.NewGuid(), ParentFlowId = root.Id, Position = 0 };
        await Assert.That(() => scenario.AssignFlow(root.Id, root, 1)).ThrowsExactly<FlowConflictException>();
        await Assert.That(() => scenario.AssignFlow(child.Id, child, 0)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => scenario.AssignFlow(root.Id, null, 0)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => scenario.AssignFlow(root.Id, root with { DomainId = "DOM-2" }, 0)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => scenario.AssignFlow(Guid.NewGuid(), root, 0)).ThrowsExactly<DefinitionRuleException>();

        Scenario assigned = scenario.AssignFlow(root.Id, root, 0);
        await Assert.That((assigned.ProcessFlowId!.Value, assigned.Version)).IsEqualTo((root.Id, 1L));
        Scenario cleared = assigned.AssignFlow(null, null, 1);
        await Assert.That(cleared.ProcessFlowId).IsNull();
        await Assert.That(cleared.Version).IsEqualTo(2);
    }

    [Test]
    public async Task Section_AdmitsAJoinerAtItsOrderAtAFreePositionWithoutSplittingAGroup()
    {
        // Arrange
        Scenario[] retained = [Placed("first", 0), Placed("second", 1, "Intake", overview: true), Placed("third", 2, "Intake"), Placed("fourth", 3)];
        var section = new ScenarioSection("Quotes", retained);

        section.Admit(Placed("fifth", 4), null);
        section.Admit(Placed("member", 5, "Checks"), null);

        // Act
        Action act = () => section.Admit(Placed("ordered", 4, sectionOrder: 0), null);

        // Assert
        await Assert.That(act).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => section.Admit(Placed("taken", 2), null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => section.Admit(Placed("split", 4, "Intake"), null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => section.Admit(Placed("elsewhere", 4, section: "Returns"), null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => section.Admit(Placed("overview", 4, "Intake", overview: true), null)).ThrowsExactly<FlowConflictException>();

        // A scenario that keeps its placement is not checked against the others, so retained disorder never blocks an edit.
        var disordered = new ScenarioSection("Quotes", [.. retained, Placed("late", 7, "Intake")]);
        disordered.Admit(retained[0] with { Title = "Renamed" }, retained[0]);
        await Assert.That(() => disordered.Admit(retained[0] with { Placement = retained[0].Placement! with { Position = 9 } }, retained[0])).ThrowsExactly<DefinitionRuleException>();

        new ScenarioSection("Returns", []).Admit(Placed("opening", 7, section: "Returns", sectionOrder: 0), null);
        await Assert.That(() => new ScenarioSection("Quotes", [Placed("other", 0, section: "Returns")])).ThrowsExactly<DefinitionRuleException>();
    }

    [Test]
    public async Task Reorder_NumbersTheWholeSectionAndAdvancesOnlyTheScenariosThatMoved()
    {
        // Arrange
        Scenario[] retained = [Placed("first", 0), Placed("second", 1, "Intake"), Placed("third", 2, "Intake"), Placed("fourth", 3)];
        var section = new ScenarioSection("Quotes", retained);

        // Act
        Scenario[] ordered = [.. section.Reorder([new("fourth", 0), new("second", 0), new("third", 0), new("first", 0)])];

        // Assert
        await Assert.That(ordered.Select(item => item.Id)).IsEquivalentTo(["fourth", "second", "third", "first"], CollectionOrdering.Matching);
        await Assert.That(ordered.Select(item => item.Placement!.Position)).IsEquivalentTo([0, 1, 2, 3], CollectionOrdering.Matching);
        await Assert.That(ordered.Select(item => item.Version)).IsEquivalentTo([1L, 0L, 0L, 1L], CollectionOrdering.Matching);
        await Assert.That(ordered[1]).IsSameReferenceAs(retained[1]);

        await Assert.That(() => section.Reorder([new("second", 0), new("first", 0), new("third", 0), new("fourth", 0)])).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => section.Reorder([new(" ", 0), new("second", 0), new("third", 0), new("fourth", 0)])).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => section.Reorder([new("first", 0), new("second", 0), new("third", 0)])).ThrowsExactly<FlowConflictException>();
        await Assert.That(() => section.Reorder([new("first", 0), new("first", 0), new("third", 0), new("fourth", 0)])).ThrowsExactly<FlowConflictException>();
        await Assert.That(() => section.Reorder([new("first", 1), new("second", 0), new("third", 0), new("fourth", 0)])).ThrowsExactly<FlowConflictException>();
    }

    [Test]
    public async Task Reorder_FilesAScenarioWithoutAPlacementInTheUnnamedSection()
    {
        // Arrange
        var loose = Scenario.Author(null, s_workspace, Domain, "loose", "Loose", Sut, null, null);
        Scenario filed = Placed("filed", 0, section: "");

        // Act
        Scenario[] ordered = [.. new ScenarioSection("", [loose, filed]).Reorder([new("loose", 0), new("filed", 0)])];

        // Assert
        await Assert.That(ordered[0].Placement).IsEqualTo(ScenarioPlacement.Unfiled);
        await Assert.That(ordered[0].Version).IsEqualTo(1);
        await Assert.That(ordered[1].Placement).IsEqualTo(ScenarioPlacement.Unfiled with { Position = 1 });
    }
}
