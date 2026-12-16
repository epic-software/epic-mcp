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
        ProcessFlow? actual = await ProcessFlowRules.ResolveParentAsync(root,
            (_, _) => throw new InvalidOperationException("A root has no parent."), CancellationToken.None);

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(await ProcessFlowRules.ResolveParentAsync(leaf, Find(middle, root), CancellationToken.None)).IsEqualTo(middle);
        await Assert.That(() => ProcessFlowRules.ResolveParentAsync(leaf, Find(middle), CancellationToken.None))
            .ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessFlowRules.ResolveParentAsync(leaf, (_, _) => Task.FromResult<ProcessFlow?>(root), CancellationToken.None))
            .ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessFlowRules.ResolveParentAsync(leaf, Find(middle with { DomainId = "DOM-2" }, root),
            CancellationToken.None)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => ProcessFlowRules.ResolveParentAsync(leaf, Find(middle with { WorkspaceId = Guid.NewGuid() }, root),
            CancellationToken.None)).ThrowsExactly<DefinitionRuleException>();

        ProcessFlow looped = root with { ParentFlowId = leaf.Id, Position = 0 };
        Func<Guid, CancellationToken, Task<ProcessFlow?>> findLoop = Find(middle, looped);
        DefinitionRuleException cycle = (await Assert.That(() =>
            ProcessFlowRules.ResolveParentAsync(leaf, (id, token) => id == leaf.Id
                ? throw new InvalidOperationException("A cycle must fail before reading the candidate.")
                : findLoop(id, token), CancellationToken.None)).ThrowsExactly<DefinitionRuleException>())!;
        await Assert.That(cycle.Message).Contains("own ancestor", StringComparison.Ordinal);
    }

    private static Func<Guid, CancellationToken, Task<ProcessFlow?>> Find(params ProcessFlow[] flows) =>
        (id, _) => Task.FromResult(flows.SingleOrDefault(flow => flow.Id == id));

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
        Task<FlowRevision> Apply(ProcessFlowEdit request) => request.ApplyAsync(
            (id, _) => Task.FromResult<ProcessFlow?>(flows.Single(flow => flow.Id == id)),
            (_, _) => Task.FromResult(false), (_, _) => Task.FromResult(new FlowContents([], [])),
            (_, _) => Task.FromResult<ProcessStep?>(null), CancellationToken.None);

        await Assert.That(() => Apply(edit with { ExpectedPreviousParentVersion = 1 })).ThrowsExactly<FlowConflictException>();
        await Assert.That(() => Apply(edit with { ExpectedParentVersion = 2 })).ThrowsExactly<FlowConflictException>();
        FlowRevision result = await Apply(edit);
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

        await Assert.That(() => edit.ApplyAsync(Find(parent, child), (_, _) => Task.FromResult(false),
                (_, _) => Task.FromResult(new FlowContents([], [])), (_, _) => Task.FromResult<ProcessStep?>(null), CancellationToken.None))
            .ThrowsExactly<FlowConflictException>();
    }

    [Test]
    public async Task ApplyAsync_AdmittedMoveUnderASibling_AsksEachFactOnceInRuleOrder()
    {
        // Arrange
        var lookups = new RecordingFlowLookups([s_oldParent with { StructureVersion = 4 }, s_sibling with { StructureVersion = 6 },
            s_moved with { StructureVersion = 2 }]);
        var edit = new ProcessFlowEdit(s_workspace, "DOM-1", s_moved.Id, "Moved", s_sibling.Id, 0, 2, 6, 4,
            [new StepEdit(s_newStep, "Check", "Checks the quote.", 1, null)], []);

        // Act
        FlowRevision revision = await lookups.ApplyAsync(edit);

        // Assert
        await Assert.That(revision.Flow.ParentFlowId).IsEqualTo(s_sibling.Id);
        await Assert.That(lookups.Calls).IsEquivalentTo([
            $"findFlow {s_moved.Id}",
            $"findFlow {s_sibling.Id}",
            $"findFlow {s_oldParent.Id}",
            $"usedAsRoot {s_moved.Id}",
            $"contents {s_moved.Id}",
            $"findStep {s_newStep}",
            $"contents {s_sibling.Id}",
        ], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ApplyAsync_RefusedMoveWithAStalePreviousParent_StopsAfterThePlacementLookups()
    {
        // Arrange
        var lookups = new RecordingFlowLookups([s_oldParent with { StructureVersion = 4 }, s_sibling with { StructureVersion = 6 },
            s_moved with { StructureVersion = 2 }]);
        var edit = new ProcessFlowEdit(s_workspace, "DOM-1", s_moved.Id, "Moved", s_sibling.Id, 0, 2, 6, 3,
            [new StepEdit(s_newStep, "Check", "Checks the quote.", 1, null)], []);

        // Act
        Func<Task> act = () => lookups.ApplyAsync(edit);

        // Assert
        await Assert.That(act).ThrowsExactly<FlowConflictException>();
        await Assert.That(lookups.Calls).IsEquivalentTo([
            $"findFlow {s_moved.Id}",
            $"findFlow {s_sibling.Id}",
            $"findFlow {s_oldParent.Id}",
            $"usedAsRoot {s_moved.Id}",
        ], CollectionOrdering.Matching);
    }

    private static readonly ProcessFlow s_oldParent = new(s_workspace, "DOM-1", new Guid("6f1c2a5e-0000-4000-8000-000000000001"),
        "Old parent", null, null, 0);

    private static readonly ProcessFlow s_sibling = new(s_workspace, "DOM-1", new Guid("6f1c2a5e-0000-4000-8000-000000000002"),
        "Sibling", s_oldParent.Id, 0, 0);

    private static readonly ProcessFlow s_moved = new(s_workspace, "DOM-1", new Guid("6f1c2a5e-0000-4000-8000-000000000003"),
        "Moved", s_oldParent.Id, 1, 0);

    private static readonly Guid s_newStep = new("6f1c2a5e-0000-4000-8000-000000000004");

    [Test]
    public async Task ApplyAsync_MoveOfAFlowThatAScenarioUsesAsItsRoot_IsRefusedAfterThePlacementLookups()
    {
        // Arrange
        var lookups = new RecordingFlowLookups([s_oldParent with { StructureVersion = 4 }, s_sibling with { StructureVersion = 6 },
            s_moved with { StructureVersion = 2 }], usedAsRoot: true);
        var edit = new ProcessFlowEdit(s_workspace, "DOM-1", s_moved.Id, "Moved", s_sibling.Id, 0, 2, 6, 4, [], []);

        // Act
        Func<Task> act = () => lookups.ApplyAsync(edit);

        // Assert
        await Assert.That(act).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(lookups.Calls).IsEquivalentTo([
            $"findFlow {s_moved.Id}",
            $"findFlow {s_sibling.Id}",
            $"findFlow {s_oldParent.Id}",
            $"usedAsRoot {s_moved.Id}",
        ], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A step that the flow does not hold but the workspace does is found through the step lookup, and it cannot move
    /// into the edited flow.
    /// </summary>
    [Test]
    public async Task ApplyAsync_AStepFoundInAnotherFlow_IsAConflict()
    {
        // Arrange
        var elsewhere = ProcessStep.Change(s_sibling, null, s_newStep, "Check", "Checks the quote.", 0, null);
        var lookups = new RecordingFlowLookups([s_oldParent, s_moved with { StructureVersion = 2 }], foundStep: elsewhere);
        var edit = new ProcessFlowEdit(s_workspace, "DOM-1", s_moved.Id, "Moved", s_oldParent.Id, 1, 2, null, null,
            [new StepEdit(s_newStep, "Check", "Checks the quote.", 0, null)], []);

        // Act
        Func<Task> act = () => lookups.ApplyAsync(edit);

        // Assert
        await Assert.That(act).ThrowsExactly<FlowConflictException>();
        await Assert.That(lookups.Calls).IsEquivalentTo([
            $"findFlow {s_moved.Id}",
            $"findFlow {s_oldParent.Id}",
            $"usedAsRoot {s_moved.Id}",
            $"contents {s_moved.Id}",
            $"findStep {s_newStep}",
        ], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Every lookup gets the token that the caller passed, so a caller that ends the edit ends the lookup it waits for.
    /// </summary>
    [Test]
    public async Task ApplyAsync_WithALiveToken_PassesItToEveryLookup()
    {
        // Arrange
        using var source = new CancellationTokenSource();
        CancellationToken live = source.Token;
        var lookups = new RecordingFlowLookups([s_oldParent with { StructureVersion = 4 }, s_sibling with { StructureVersion = 6 },
            s_moved with { StructureVersion = 2 }]);
        var edit = new ProcessFlowEdit(s_workspace, "DOM-1", s_moved.Id, "Moved", s_sibling.Id, 0, 2, 6, 4,
            [new StepEdit(s_newStep, "Check", "Checks the quote.", 1, null)], []);

        // Act
        await lookups.ApplyAsync(edit, live);

        // Assert
        await Assert.That(lookups.Tokens).IsEquivalentTo([live, live, live, live, live, live, live], CollectionOrdering.Matching);
    }

    // Answers the flow rules from fixed flows with empty contents and records every lookup, and its token, in the order
    // it is asked.
    private sealed class RecordingFlowLookups(ProcessFlow[] flows, bool usedAsRoot = false, ProcessStep? foundStep = null)
    {
        public List<string> Calls { get; } = [];

        public List<CancellationToken> Tokens { get; } = [];

        public Task<FlowRevision> ApplyAsync(ProcessFlowEdit edit, CancellationToken cancellationToken = default) => edit.ApplyAsync(
            (id, token) =>
            {
                Record($"findFlow {id}", token);
                return Task.FromResult(flows.SingleOrDefault(flow => flow.Id == id));
            },
            (id, token) =>
            {
                Record($"usedAsRoot {id}", token);
                return Task.FromResult(usedAsRoot);
            },
            (id, token) =>
            {
                Record($"contents {id}", token);
                return Task.FromResult(new FlowContents([], []));
            },
            (id, token) =>
            {
                Record($"findStep {id}", token);
                return Task.FromResult(foundStep);
            },
            cancellationToken);

        private void Record(string call, CancellationToken token)
        {
            Calls.Add(call);
            Tokens.Add(token);
        }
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
