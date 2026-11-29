using Epic.Designer.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "designer-scenario-flows")]
public sealed class DesignerProcessFlowTests
{
    private static readonly Guid s_workspace = Guid.NewGuid();

    private static ProcessFlow Flow(Guid? parent = null, int? position = null) =>
        new(s_workspace, "DOM-1", Guid.NewGuid(), "Flow", parent, position, 0);

    [Fact]
    public void ValidateParent_GivesARootNoPositionAndAChildBoth()
    {
        ProcessFlow root = Flow();

        ProcessFlowRules.ValidateParent(root, [], usedAsRoot: true);
        ProcessFlowRules.ValidateParent(Flow(root.Id, 0), [root], usedAsRoot: false);
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidateParent(Flow(null, 0), [], usedAsRoot: false));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidateParent(Flow(root.Id, null), [root], usedAsRoot: false));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidateParent(Flow(root.Id, -1), [root], usedAsRoot: false));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidateParent(Flow() with { Name = " " }, [], usedAsRoot: false));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidateParent(Flow(root.Id, 0), [root], usedAsRoot: true));
    }

    [Fact]
    public void ValidateParent_RequiresTheWholeChainInOneWorkspaceAndDomainWithoutACycle()
    {
        ProcessFlow root = Flow();
        ProcessFlow middle = Flow(root.Id, 0);
        ProcessFlow leaf = Flow(middle.Id, 0);

        ProcessFlowRules.ValidateParent(leaf, [middle, root], usedAsRoot: false);
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidateParent(leaf, [middle], usedAsRoot: false));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidateParent(leaf, [root], usedAsRoot: false));
        Assert.Throws<DefinitionRuleException>(() =>
            ProcessFlowRules.ValidateParent(leaf, [middle with { DomainId = "DOM-2" }, root], usedAsRoot: false));
        Assert.Throws<DefinitionRuleException>(() =>
            ProcessFlowRules.ValidateParent(leaf, [middle with { WorkspaceId = Guid.NewGuid() }, root], usedAsRoot: false));

        ProcessFlow looped = root with { ParentFlowId = leaf.Id, Position = 0 };
        DefinitionRuleException cycle = Assert.Throws<DefinitionRuleException>(() =>
            ProcessFlowRules.ValidateParent(leaf, [middle, looped, leaf], usedAsRoot: false));
        Assert.Contains("own ancestor", cycle.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateOrder_SharesOnePositionSpaceBetweenActiveStepsAndChildFlows()
    {
        ProcessFlow root = Flow();
        ProcessStep Step(int position, bool retired = false) => new(s_workspace, "DOM-1", Guid.NewGuid(), root.Id, "Step",
            "Does the work.", position, retired ? DateTimeOffset.UnixEpoch : null);

        ProcessFlowRules.ValidateOrder([Flow(root.Id, 1)], [Step(0), Step(2), Step(1, retired: true)]);
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidateOrder([Flow(root.Id, 1)], [Step(1)]));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidateOrder([], [Step(0), Step(0)]));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidateOrder([Flow(root.Id, 0), Flow(root.Id, 0)], []));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidateOrder([Flow()], []));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidateOrder([], [Step(-1)]));
    }

    [Fact]
    public void Step_KeepsItsFlowAndCannotChangeAfterRetirement()
    {
        ProcessFlow flow = Flow();
        var id = Guid.NewGuid();

        var created = ProcessStep.Change(flow, null, id, " Build ", "Build the quote.", 0, null);
        Assert.Equal("Build", created.Label);
        Assert.Equal(flow.Id, created.ProcessFlowId);
        Assert.Throws<DefinitionRuleException>(() => ProcessStep.Change(flow, null, Guid.NewGuid(), "", "Text.", 0, null));
        Assert.Throws<FlowConflictException>(() => ProcessStep.Change(flow, null, Guid.NewGuid(), "New", "Text.", 0, DateTimeOffset.UnixEpoch));
        Assert.Throws<FlowConflictException>(() => ProcessStep.Change(Flow(), created, id, "Build", "Text.", 0, null));
        Assert.Throws<FlowConflictException>(() => ProcessStep.Change(flow, created, Guid.NewGuid(), "Build", "Text.", 0, null));

        var retired = ProcessStep.Change(flow, created, id, "ignored", "ignored", 5, DateTimeOffset.UnixEpoch);
        Assert.Equal(created with { RetiredAtUtc = DateTimeOffset.UnixEpoch }, retired);
        Assert.Throws<FlowConflictException>(() => ProcessStep.Change(flow, retired, id, "Build", "Text.", 0, null));
    }
}
