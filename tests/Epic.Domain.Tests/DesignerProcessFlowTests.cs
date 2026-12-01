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
    public void ValidatePlacement_GivesARootNoPositionAndAChildBoth()
    {
        ProcessFlow root = Flow();

        ProcessFlowRules.ValidatePlacement(root, usedAsRoot: true);
        ProcessFlowRules.ValidatePlacement(Flow(root.Id, 0), usedAsRoot: false);
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidatePlacement(Flow(null, 0), usedAsRoot: false));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidatePlacement(Flow(root.Id, null), usedAsRoot: false));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidatePlacement(Flow(root.Id, -1), usedAsRoot: false));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidatePlacement(Flow() with { Name = " " }, usedAsRoot: false));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ValidatePlacement(Flow(root.Id, 0), usedAsRoot: true));
    }

    [Fact]
    public void ResolveParent_RequiresTheWholeChainInOneWorkspaceAndDomainWithoutACycle()
    {
        ProcessFlow root = Flow();
        ProcessFlow middle = Flow(root.Id, 0);
        ProcessFlow leaf = Flow(middle.Id, 0);

        Assert.Null(ProcessFlowRules.ResolveParent(root, _ => throw new InvalidOperationException("A root has no parent.")));
        Assert.Equal(middle, ProcessFlowRules.ResolveParent(leaf, Find(middle, root)));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ResolveParent(leaf, Find(middle)));
        Assert.Throws<DefinitionRuleException>(() => ProcessFlowRules.ResolveParent(leaf, _ => root));
        Assert.Throws<DefinitionRuleException>(() =>
            ProcessFlowRules.ResolveParent(leaf, Find(middle with { DomainId = "DOM-2" }, root)));
        Assert.Throws<DefinitionRuleException>(() =>
            ProcessFlowRules.ResolveParent(leaf, Find(middle with { WorkspaceId = Guid.NewGuid() }, root)));

        ProcessFlow looped = root with { ParentFlowId = leaf.Id, Position = 0 };
        Func<Guid, ProcessFlow?> findLoop = Find(middle, looped);
        DefinitionRuleException cycle = Assert.Throws<DefinitionRuleException>(() =>
            ProcessFlowRules.ResolveParent(leaf, id => id == leaf.Id
                ? throw new InvalidOperationException("A cycle must fail before reading the candidate.")
                : findLoop(id)));
        Assert.Contains("own ancestor", cycle.Message, StringComparison.Ordinal);
    }

    private static Func<Guid, ProcessFlow?> Find(params ProcessFlow[] flows) =>
        id => flows.SingleOrDefault(flow => flow.Id == id);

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
