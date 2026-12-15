using Epic.Designer.Domain;

namespace Epic.Domain.Tests;

[Property("Requirement", "designer-scenario-flows")]
public sealed class DesignerProcessFlowTests
{
    private ProcessFlow Sut { get; } = Flow();

    private static readonly Guid s_workspace = Guid.NewGuid();

    private static ProcessFlow Flow(Guid? parent = null, int? position = null) =>
        new(s_workspace, "DOM-1", Guid.NewGuid(), "Flow", parent, position, 0);

    [Test]
    public async Task ValidatePlacement_GivesARootNoPositionAndAChildBoth()
    {
        // Arrange
        ProcessFlow root = Sut;

        ProcessFlowRules.ValidatePlacement(root, usedAsRoot: true);
        ProcessFlowRules.ValidatePlacement(Flow(root.Id, 0), usedAsRoot: false);

        // Act
        Action act = () => ProcessFlowRules.ValidatePlacement(Flow(null, 0), usedAsRoot: false);

        // Assert
        await Assert.That(act).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessFlowRules.ValidatePlacement(Flow(root.Id, null), usedAsRoot: false)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessFlowRules.ValidatePlacement(Flow(root.Id, -1), usedAsRoot: false)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessFlowRules.ValidatePlacement(Flow() with { Name = " " }, usedAsRoot: false)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessFlowRules.ValidatePlacement(Flow(root.Id, 0), usedAsRoot: true)).ThrowsExactly<DefinitionRuleException>();
    }

    [Test]
    public async Task ResolveParent_RequiresTheWholeChainInOneWorkspaceAndDomainWithoutACycle()
    {
        // Arrange
        ProcessFlow root = Sut;
        ProcessFlow middle = Flow(root.Id, 0);
        ProcessFlow leaf = Flow(middle.Id, 0);

        // Act
        ProcessFlow? actual = ProcessFlowRules.ResolveParent(root, _ => throw new InvalidOperationException("A root has no parent."));

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(ProcessFlowRules.ResolveParent(leaf, Find(middle, root))).IsEqualTo(middle);
        await Assert.That(() => ProcessFlowRules.ResolveParent(leaf, Find(middle))).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessFlowRules.ResolveParent(leaf, _ => root)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() =>
            ProcessFlowRules.ResolveParent(leaf, Find(middle with { DomainId = "DOM-2" }, root))).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() =>
            ProcessFlowRules.ResolveParent(leaf, Find(middle with { WorkspaceId = Guid.NewGuid() }, root))).ThrowsExactly<DefinitionRuleException>();

        ProcessFlow looped = root with { ParentFlowId = leaf.Id, Position = 0 };
        Func<Guid, ProcessFlow?> findLoop = Find(middle, looped);
        DefinitionRuleException cycle = (await Assert.That(() =>
            ProcessFlowRules.ResolveParent(leaf, id => id == leaf.Id
                ? throw new InvalidOperationException("A cycle must fail before reading the candidate.")
                : findLoop(id))).ThrowsExactly<DefinitionRuleException>())!;
        await Assert.That(cycle.Message).Contains("own ancestor", StringComparison.Ordinal);
    }

    private static Func<Guid, ProcessFlow?> Find(params ProcessFlow[] flows) =>
        id => flows.SingleOrDefault(flow => flow.Id == id);

    [Test]
    public async Task ValidateOrder_SharesOnePositionSpaceBetweenActiveStepsAndChildFlows()
    {
        // Arrange
        ProcessFlow root = Sut;
        ProcessStep Step(int position, bool retired = false) => new(s_workspace, "DOM-1", Guid.NewGuid(), root.Id, "Step",
            "Does the work.", position, retired ? DateTimeOffset.UnixEpoch : null);

        ProcessFlowRules.ValidateOrder([Flow(root.Id, 1)], [Step(0), Step(2), Step(1, retired: true)]);

        // Act
        Action act = () => ProcessFlowRules.ValidateOrder([Flow(root.Id, 1)], [Step(1)]);

        // Assert
        await Assert.That(act).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessFlowRules.ValidateOrder([], [Step(0), Step(0)])).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessFlowRules.ValidateOrder([Flow(root.Id, 0), Flow(root.Id, 0)], [])).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessFlowRules.ValidateOrder([Flow()], [])).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessFlowRules.ValidateOrder([], [Step(-1)])).ThrowsExactly<DefinitionRuleException>();
    }

    [Test]
    public async Task Move_RequiresBothParentVersionsAndAdvancesEachOnce()
    {
        ProcessFlow old = Flow() with { StructureVersion = 2 };
        ProcessFlow parent = Flow() with { StructureVersion = 3 };
        ProcessFlow child = Flow(old.Id, 0);
        ProcessFlow[] flows = [old, parent, child];
        var edit = new ProcessFlowEdit(s_workspace, child.DomainId, child.Id, child.Name, parent.Id, 1, 0, 3, 2, [], []);
        FlowRevision Apply(ProcessFlowEdit request) => request.Apply(id => flows.Single(flow => flow.Id == id),
            _ => false, _ => new([], []), _ => null);

        await Assert.That(() => Apply(edit with { ExpectedPreviousParentVersion = 1 })).ThrowsExactly<FlowConflictException>();
        await Assert.That(() => Apply(edit with { ExpectedParentVersion = 2 })).ThrowsExactly<FlowConflictException>();
        FlowRevision result = Apply(edit);
        await Assert.That(result.Flow).IsEqualTo(child.Advance() with { ParentFlowId = parent.Id, Position = 1 });
        await Assert.That(result.RelatedChanges).IsEquivalentTo([old.Advance(), parent.Advance()]);
    }

    [Test]
    public async Task Move_ConflictsWhenThePreviousParentIsMissing()
    {
        ProcessFlow parent = Sut;
        ProcessFlow child = Flow(Guid.NewGuid(), 0);
        var edit = new ProcessFlowEdit(s_workspace, child.DomainId, child.Id, child.Name, parent.Id, 0,
            child.StructureVersion, parent.StructureVersion, 0, [], []);

        await Assert.That(() => edit.Apply(Find(parent, child), _ => false, _ => new([], []), _ => null))
            .ThrowsExactly<FlowConflictException>();
    }

    [Test]
    public async Task Step_KeepsItsFlowAndCannotChangeAfterRetirement()
    {
        // Arrange
        ProcessFlow flow = Sut;
        var id = Guid.NewGuid();

        // Act
        var created = ProcessStep.Change(flow, null, id, " Build ", "Build the quote.", 0, null);

        // Assert
        await Assert.That(created.Label).IsEqualTo("Build");
        await Assert.That(created.ProcessFlowId).IsEqualTo(flow.Id);
        await Assert.That(() => ProcessStep.Change(flow, null, Guid.NewGuid(), "", "Text.", 0, null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessStep.Change(flow, null, Guid.NewGuid(), "New", "Text.", 0, DateTimeOffset.UnixEpoch)).ThrowsExactly<FlowConflictException>();
        await Assert.That(() => ProcessStep.Change(Flow(), created, id, "Build", "Text.", 0, null)).ThrowsExactly<FlowConflictException>();
        await Assert.That(() => ProcessStep.Change(flow, created, Guid.NewGuid(), "Build", "Text.", 0, null)).ThrowsExactly<FlowConflictException>();

        var retired = ProcessStep.Change(flow, created, id, "ignored", "ignored", 5, DateTimeOffset.UnixEpoch);
        await Assert.That(retired).IsEqualTo(created with { RetiredAtUtc = DateTimeOffset.UnixEpoch });
        await Assert.That(() => ProcessStep.Change(flow, retired, id, "Build", "Text.", 0, null)).ThrowsExactly<FlowConflictException>();
    }
}
