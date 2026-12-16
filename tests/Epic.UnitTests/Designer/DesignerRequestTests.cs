using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Requests;
using Epic.Testing;
using static Epic.UnitTests.Designer.DesignerRequestHarness;

namespace Epic.UnitTests.Designer;

/// <summary>
/// Verifies each typed Designer request through the pipeline: the one service operation it calls with the mapped
/// arguments, the effects of its receipt, and the refusal that each answer of the store and each failure of a
/// service becomes.
/// </summary>
public sealed class DesignerRequestTests
{
    private const string DomainId = "DOM-1";
    private const string ConceptId = "CON-2";
    private const string FieldId = "FIELD-3";
    private const string ScenarioId = "accept-order";
    private static readonly Guid s_flow = new("0f8fad5b-d9cb-469f-a165-70867728950e");
    private static readonly Guid s_parent = new("6c1f0a2b-3d4e-4f5a-9b6c-7d8e9f0a1b2c");
    private static readonly Guid s_child = new("7d2a1b3c-4e5f-4a6b-8c7d-8e9f0a1b2c3d");
    private static readonly Guid s_step = new("8e3b2c4d-5f6a-4b7c-9d8e-9f0a1b2c3d4e");
    private static readonly Guid s_other = new("9f4c3d5e-6a7b-4c8d-ae9f-0a1b2c3d4e5f");
    private static readonly string s_domain = DesignerAddress.OfDomain(WorkspaceId, DomainId);
    private static readonly string s_concept = DesignerAddress.OfConcept(WorkspaceId, DomainId, ConceptId);
    private static readonly string s_field = DesignerAddress.OfField(WorkspaceId, DomainId, ConceptId, FieldId);
    private static readonly string s_relationship = DesignerAddress.OfRelationship(WorkspaceId, DomainId, ConceptId, "customer");
    private static readonly string s_scenario = DesignerAddress.OfScenario(WorkspaceId, DomainId, ScenarioId);
    private static readonly string s_flowAddress = DesignerAddress.OfFlow(WorkspaceId, DomainId, s_flow);
    private static readonly string s_requirement = DesignerAddress.OfRequirement(WorkspaceId, "req-7");

    private static readonly ScenarioNarrative s_narrative = new("Turns a request into an order.",
        new ScenarioStartingFacts(["The customer has an account."], ["Stock is current."]),
        new ScenarioInteraction("Clerk", "An order arrives.", ["Product list"], ["Check stock"]),
        ["The order is confirmed."], [new ScenarioOutcome("Out of stock", "The order waits.")], [new ScenarioQuestion("Who pays?", "Pricing")],
        "Section 2", new ScenarioPlacement("Sales", "", 0, 1));

    private readonly DesignerRequestHarness _harness = new();

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveDomain_WorkspaceTarget_CreatesTheDomainWithEveryField()
    {
        // Arrange
        _harness.Services.Answer = new DomainDetail("DOM-9", WorkspaceId, "Ordering", "Takes orders.", "Web shop", "Returns", "First cut", "Draft", 0);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveDomainRequest.TypeName, DesignerAddress.OfWorkspace(WorkspaceId),
            new SaveDomainInput("Ordering", "Takes orders.", "Draft", "Web shop", "Returns", "First cut"));

        // Assert
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Applied);
        await Assert.That(_harness.Services.Calls).IsEquivalentTo([Call("SaveDomainAsync", WorkspaceId, null,
            new DomainInput("Ordering", "Takes orders.", "Web shop", "Returns", "First cut", "Draft"))]);
        await Assert.That(receipt.Effects).IsEquivalentTo([new RequestEffect("created", DesignerAddress.OfDomain(WorkspaceId, "DOM-9"), null, "0")]);
        await Assert.That(receipt.Difference).IsEqualTo("Context Ordering created.");
        await Assert.That(_harness.Store.Runs).IsEquivalentTo([(RequestId, WorkspaceId)]);
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveConcept_ConceptTarget_EditsAtTheExpectedVersion()
    {
        // Arrange
        _harness.Services.Answer = new ConceptDetail(ConceptId, DomainId, "Order", "A request to buy.", "AggregateRoot", "Core", "Approved", 5);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveConceptRequest.TypeName, s_concept,
            new SaveConceptInput("Order", "A request to buy.", "Approved", "AggregateRoot", "Core"), "4");

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo([Call("SaveConceptAsync", WorkspaceId, DomainId, ConceptId,
            new ConceptInput("Order", "A request to buy.", "AggregateRoot", "Core", "Approved", 4))]);
        await Assert.That(receipt.Effects).IsEquivalentTo([new RequestEffect("revised", s_concept, "4", "5")]);
        await Assert.That(receipt.Difference).IsEqualTo("Concept Order changed.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task CreateMember_ConceptTarget_CreatesTheConceptAndItsRelationship()
    {
        // Arrange
        _harness.Services.Answer = new ConceptDetail("CON-7", DomainId, "Order line", "One product.", "Entity", "", "Draft", 0);
        _harness.Services.Domains.Enqueue(Model(6, new RelationshipDetail(DomainId, ConceptId, "lines", "CON-7", "Contains", 0)));

        // Act
        RequestReceipt receipt = await _harness.RunAsync(CreateMemberRequest.TypeName, s_concept,
            new CreateMemberInput(" lines ", new SaveConceptInput("Order line", "One product.", "Draft", "Entity", "Per product")));

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo([Call("CreateMemberAsync", WorkspaceId, DomainId, ConceptId, " lines ",
            new ConceptInput("Order line", "One product.", "Entity", "Per product", "Draft"))]);
        await Assert.That(receipt.Effects).IsEquivalentTo(
        [
            new RequestEffect("created", DesignerAddress.OfConcept(WorkspaceId, DomainId, "CON-7"), null, "0"),
            new RequestEffect("created", DesignerAddress.OfRelationship(WorkspaceId, DomainId, ConceptId, "lines"), null, "0")
        ], CollectionOrdering.Matching);
        await Assert.That(receipt.Difference).IsEqualTo("Concept Order line created and contained at the role lines.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveField_ConceptTarget_CreatesTheField()
    {
        // Arrange
        _harness.Services.Answer = new FieldDetail(FieldId, DomainId, ConceptId, "Total", "Money", true, "Gross", 0);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveFieldRequest.TypeName, s_concept, new SaveFieldInput("Total", "Money", true, "Gross"));

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo([Call("SaveFieldAsync", WorkspaceId, DomainId, ConceptId, null,
            new FieldInput("Total", "Money", true, "Gross"))]);
        await Assert.That(receipt.Effects).IsEquivalentTo([new RequestEffect("created", s_field, null, "0")]);
        await Assert.That(receipt.Difference).IsEqualTo("Field Total created.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RemoveField_FieldTarget_RemovesItAtTheExpectedVersion()
    {
        // Act
        RequestReceipt receipt = await _harness.RunAsync(RemoveFieldRequest.TypeName, s_field, new RemoveFieldInput(), "6");

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo([Call("RemoveFieldAsync", WorkspaceId, DomainId, ConceptId, FieldId, 6L)]);
        await Assert.That(receipt.Effects).IsEquivalentTo([new RequestEffect("removed", s_field, "6")]);
        await Assert.That(receipt.Difference).IsEqualTo("Field FIELD-3 removed.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveRelationship_ExpectedVersion_ReplacesTheRelationshipAtTheRole()
    {
        // Arrange
        _harness.Services.Answer = new RelationshipDetail(DomainId, ConceptId, "customer", "CON-5", "References", 3);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveRelationshipRequest.TypeName, s_relationship,
            new SaveRelationshipInput("CON-5", "References"), "2");

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo(
            [Call("SaveRelationshipAsync", WorkspaceId, DomainId, ConceptId, "customer", "CON-5", "References", 2L)]);
        await Assert.That(receipt.Effects).IsEquivalentTo([new RequestEffect("revised", s_relationship, "2", "3")]);
        await Assert.That(receipt.Difference).IsEqualTo("References relationship at the role customer saved.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RemoveRelationship_Reason_RemovesItAndNamesTheNewVersionOfTheDomain()
    {
        // Arrange
        _harness.Services.Domains.Enqueue(Model(4));
        _harness.Services.Domains.Enqueue(Model(5));

        // Act
        RequestReceipt receipt = await _harness.RunAsync(RemoveRelationshipRequest.TypeName, s_relationship,
            new RemoveRelationshipInput("Orders refer to customers now."), "3");

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo([Call("RemoveRelationshipAsync", WorkspaceId, DomainId, ConceptId, "customer", 3L)]);
        await Assert.That(receipt.Effects).IsEquivalentTo(
            [new RequestEffect("removed", s_relationship, "3"), new RequestEffect("revised", s_domain, "4", "5")], CollectionOrdering.Matching);
        await Assert.That(receipt.Difference).IsEqualTo("Relationship at the role customer removed. Reason: Orders refer to customers now.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task CreateScenario_Plan_CreatesWithTheRequestIdAsItsKey()
    {
        // Arrange
        _harness.Services.Answer = new ScenarioCreationReceipt(new ScenarioDetail(WorkspaceId, DomainId, ScenarioId, "Accept an order", s_narrative, s_flow, 0),
            [new ScenarioCreationIdentity("root", s_flow), new ScenarioCreationIdentity("pay", s_child)],
            [new ScenarioCreationIdentity("check", s_step), new ScenarioCreationIdentity("charge", s_parent)], []);
        _harness.Services.Flows[s_flow] = new ProcessFlowResult(new ProcessFlowDetail(s_flow, "Accept an order", null, null, 1),
            [Step(s_step, s_flow, "Check stock")], [1]);
        _harness.Services.Flows[s_child] = new ProcessFlowResult(new ProcessFlowDetail(s_child, "Take payment", s_flow, 1, 0),
            [Step(s_parent, s_child, "Charge")], []);
        CreateScenarioInput input = Creation(dryRun: null);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(CreateScenarioRequest.TypeName, s_domain, input);

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo([Call("CreateAsync", Plan(), RequestId)]);
        await Assert.That(receipt.Effects).IsEquivalentTo(
        [
            new RequestEffect("created", s_scenario, null, "0"),
            new RequestEffect("created", s_flowAddress, null, "1") { Name = "root" },
            new RequestEffect("created", DesignerAddress.OfFlow(WorkspaceId, DomainId, s_child), null, "0") { Name = "pay" },
            new RequestEffect("created", DesignerAddress.OfStep(WorkspaceId, DomainId, s_flow, s_step)) { Name = "check" },
            new RequestEffect("created", DesignerAddress.OfStep(WorkspaceId, DomainId, s_child, s_parent)) { Name = "charge" }
        ], CollectionOrdering.Matching);
        await Assert.That(receipt.Difference).IsEqualTo("Scenario Accept an order created with 2 flows, 2 steps and 0 requirement links.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task CreateScenario_DryRun_LooksTheRequestUpAndStoresNothing()
    {
        // Arrange
        _harness.Services.Answer = new ScenarioCreationPreview(ScenarioId, "Accept an order", s_narrative,
            [new ScenarioFlowPreview("root", null, "Accept an order", null, [new ScenarioStepInput("check", "Check stock", "Stock is checked.", 0)])], []);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(CreateScenarioRequest.TypeName, s_domain, Creation(dryRun: true));

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo([Call("PreviewAsync", Plan())]);
        await Assert.That(_harness.Store.Runs).IsEquivalentTo([(RequestId, WorkspaceId)]);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Applied);
        await Assert.That(receipt.Effects).IsEmpty();
        await Assert.That(receipt.Difference)
            .IsEqualTo("Dry run: nothing was stored. Scenario Accept an order would be created with 1 flow, 1 step and 0 requirement links.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task CreateScenario_DryRunWithAReusedRequestId_IsRefusedWithoutAPreview()
    {
        // Arrange
        _harness.Store.Reused = true;

        // Act
        RequestReceipt receipt = await _harness.RunAsync(CreateScenarioRequest.TypeName, s_domain, Creation(dryRun: true));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.RequestIdReused);
        await Assert.That(_harness.Services.Calls).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task CreateScenario_DryRunFalse_IsRefusedBeforeTheStore()
    {
        // Act
        RequestReceipt receipt = await _harness.RunAsync(CreateScenarioRequest.TypeName, s_domain, Creation(dryRun: false));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.InvalidInput);
        await Assert.That(receipt.Field).IsEqualTo("input.dryRun");
        await Assert.That(_harness.Store.Runs).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveScenario_NewFlowId_CreatesTheScenarioAndItsRootFlow()
    {
        // Arrange
        _harness.Services.Answer = new ScenarioDetail(WorkspaceId, DomainId, ScenarioId, "Accept an order", s_narrative, s_flow, 0);
        _harness.Services.Flows[s_flow] = new ProcessFlowResult(new ProcessFlowDetail(s_flow, "Accept an order", null, null, 0), [], []);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveScenarioRequest.TypeName, s_scenario,
            new SaveScenarioInput("Accept an order", s_narrative, s_flow.ToString("D")));

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo(
            [Call("SaveScenarioAsync", new SaveScenario(WorkspaceId, DomainId, ScenarioId, "Accept an order", s_narrative, null, s_flow))]);
        await Assert.That(receipt.Effects).IsEquivalentTo(
            [new RequestEffect("created", s_scenario, null, "0"), new RequestEffect("created", s_flowAddress, null, "0")], CollectionOrdering.Matching);
        await Assert.That(receipt.Difference).IsEqualTo("Scenario Accept an order saved with a new root flow.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task ReorderScenarios_Order_NamesOnlyTheScenariosWhoseVersionChanged()
    {
        // Arrange
        _harness.Services.Answer = new[]
        {
            new ScenarioDetail(WorkspaceId, DomainId, "take-payment", "Take payment", s_narrative, null, 3),
            new ScenarioDetail(WorkspaceId, DomainId, ScenarioId, "Accept an order", s_narrative, null, 4)
        };
        ScenarioOrderItem[] order = [new("take-payment", 2), new(ScenarioId, 4)];

        // Act
        RequestReceipt receipt = await _harness.RunAsync(ReorderScenariosRequest.TypeName, s_domain, new ReorderScenariosInput("Sales", order));

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo([Call("ReorderScenariosAsync", new ReorderScenarios(WorkspaceId, DomainId, "Sales", order))]);
        await Assert.That(receipt.Effects).IsEquivalentTo(
            [new RequestEffect("revised", DesignerAddress.OfScenario(WorkspaceId, DomainId, "take-payment"), "2", "3")]);
        await Assert.That(receipt.Difference).IsEqualTo("Section Sales reordered.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SetScenarioFlow_FlowId_AssignsItAtTheExpectedVersion()
    {
        // Arrange
        _harness.Services.Answer = new ScenarioDetail(WorkspaceId, DomainId, ScenarioId, "Accept an order", s_narrative, s_flow, 5);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SetScenarioFlowRequest.TypeName, s_scenario, new SetScenarioFlowInput(s_flow.ToString("D")), "4");

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo(
            [Call("SetScenarioFlowAsync", new SetScenarioFlow(WorkspaceId, DomainId, ScenarioId, s_flow, 4))]);
        await Assert.That(receipt.Effects).IsEquivalentTo([new RequestEffect("revised", s_scenario, "4", "5")]);
        await Assert.That(receipt.Difference).IsEqualTo("Scenario Accept an order has a new root flow.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveFlow_ExpectedVersion_EditsTheFlowAndNamesEveryFlowWhoseVersionChanged()
    {
        // Arrange
        _harness.Services.Answer = new ProcessFlowResult(new ProcessFlowDetail(s_flow, "Check out", s_parent, 2, 8), [], []);
        _harness.Services.FlowLists.Enqueue(
        [
            new ProcessFlowDetail(s_flow, "Check out", s_parent, 2, 7),
            new ProcessFlowDetail(s_parent, "Order", null, null, 3),
            new ProcessFlowDetail(s_child, "Pay", s_flow, 0, 5),
            new ProcessFlowDetail(s_other, "Ship", null, null, 2)
        ]);
        _harness.Services.FlowLists.Enqueue(
        [
            new ProcessFlowDetail(s_flow, "Check out", s_parent, 2, 8),
            new ProcessFlowDetail(s_parent, "Order", null, null, 4),
            new ProcessFlowDetail(s_child, "Pay", s_flow, 1, 6),
            new ProcessFlowDetail(s_other, "Ship", null, null, 2)
        ]);
        var input = new SaveFlowInput("Check out", s_parent.ToString("D"), 2, 3, 9,
            [new FlowStepInput(s_step.ToString("D"), "Check stock", "Stock is checked.", 0, true)],
            [new FlowChildPositionInput(s_child.ToString("D"), 1, 5)]);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveFlowRequest.TypeName, s_flowAddress, input, "7");

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo([Call("SaveFlowAsync", new SaveProcessFlow(WorkspaceId, DomainId, s_flow, "Check out", s_parent, 2,
            7, 3, 9, [new ProcessStepInput(s_step, "Check stock", "Stock is checked.", 0, true)], [new ChildFlowPositionInput(s_child, 1, 5)]))]);
        await Assert.That(receipt.Effects).IsEquivalentTo(
        [
            new RequestEffect("revised", s_flowAddress, "7", "8"),
            new RequestEffect("revised", DesignerAddress.OfFlow(WorkspaceId, DomainId, s_parent), "3", "4"),
            new RequestEffect("revised", DesignerAddress.OfFlow(WorkspaceId, DomainId, s_child), "5", "6")
        ], CollectionOrdering.Matching);
        await Assert.That(receipt.Difference).IsEqualTo("Flow Check out changed.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveConcept_ReusedRequestId_IsRefusedWithoutCallingTheService()
    {
        // Arrange
        _harness.Store.Reused = true;

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveConceptRequest.TypeName, s_domain, new SaveConceptInput("Order", "A request to buy.", "Draft"));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.RequestIdReused);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
        await Assert.That(_harness.Services.Calls).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveField_Repeat_AnswersWhatTheFirstSendMadeWithoutCallingTheService()
    {
        // Arrange
        RequestEffect kept = new("created", s_field, null, "0");
        _harness.Store.Repeat = new RequestMade([kept], "Field Total created.");

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveFieldRequest.TypeName, s_concept, new SaveFieldInput("Total", "Money", true));

        // Assert
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.AlreadyApplied);
        await Assert.That(receipt.Effects).IsEquivalentTo([kept]);
        await Assert.That(_harness.Services.Calls).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveField_ValidationFailure_IsRefusedAsARuleViolation()
    {
        // Arrange
        _harness.Services.Failure = new DesignerValidationException("Name is required.");

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveFieldRequest.TypeName, s_concept, new SaveFieldInput(" ", "Money", true));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.RuleViolated);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
        await Assert.That(receipt.Message).IsEqualTo("Name is required.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveScenario_Conflict_IsRefusedAsAChangedHead()
    {
        // Arrange
        _harness.Services.Failure = new DesignerConflictException("The model changed. Reload it before editing.");

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveScenarioRequest.TypeName, s_scenario, new SaveScenarioInput("Accept an order", s_narrative), "3");

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.HeadChanged);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
        await Assert.That(receipt.Retry).IsEqualTo(RequestRetry.Refresh);
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task CreateScenario_ScenarioExists_IsRefusedAsExistingWithItsAddress()
    {
        // Arrange
        _harness.Services.Failure = new DesignerConflictException("Scenario 'accept-order' already exists.", DesignerConflictReason.AlreadyExists);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(CreateScenarioRequest.TypeName, s_domain, Creation(dryRun: null));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.AlreadyExists);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
        await Assert.That(receipt.Current).IsEquivalentTo(new Dictionary<string, string> { ["scenario"] = s_scenario });
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task CreateScenario_CreationKeyReused_IsRefusedAsAReusedRequestId()
    {
        // Arrange
        _harness.Services.Failure = new DesignerConflictException("The creation key was used for another scenario.", DesignerConflictReason.KeyReused);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(CreateScenarioRequest.TypeName, s_domain, Creation(dryRun: null));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.RequestIdReused);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task LinkRequirement_DifferentWording_IsRefusedAsExistingWithTheRequirement()
    {
        // Arrange
        _harness.Services.Requirements = [new RequirementDetail("REQ-7", "Orders are confirmed.", "c4d5")];
        _harness.Services.Failure = new DesignerConflictException("The requirement exists with different wording.", DesignerConflictReason.DifferentWording);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(LinkRequirementRequest.TypeName, s_requirement,
            new LinkRequirementInput(s_step.ToString("D"), "Orders are checked."));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.AlreadyExists);
        await Assert.That(receipt.Current).IsEquivalentTo(new Dictionary<string, string> { ["requirement"] = DesignerAddress.OfRequirement(WorkspaceId, "REQ-7") });
        await Assert.That(receipt.Next).Contains("designer.edit_requirement");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task LinkRequirement_RetiredStep_IsRefusedAsARuleOfTheStepField()
    {
        // Arrange
        _harness.Services.Requirements = [new RequirementDetail("REQ-7", "Orders are confirmed.", "c4d5")];
        _harness.Services.Failure = new DesignerConflictException("A retired step cannot be changed.", DesignerConflictReason.StepRetired);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(LinkRequirementRequest.TypeName, s_requirement, new LinkRequirementInput(s_step.ToString("D")));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.RuleViolated);
        await Assert.That(receipt.Field).IsEqualTo("input.stepId");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveScenario_NewFlowIdOfAFlowThatExists_IsRefusedAsExistingAtThatField()
    {
        // Arrange
        _harness.Services.Failure = new DesignerConflictException("The scenario already has a root flow.", DesignerConflictReason.FlowAssigned);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveScenarioRequest.TypeName, s_scenario,
            new SaveScenarioInput("Accept an order", s_narrative, s_flow.ToString("D")));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.AlreadyExists);
        await Assert.That(receipt.Field).IsEqualTo("input.newProcessFlowId");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveFlow_StepOfAnotherFlow_IsRefusedAsARuleViolation()
    {
        // Arrange
        _harness.Services.Failure = new DesignerConflictException("The step belongs to another flow.", DesignerConflictReason.StepInOtherFlow);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveFlowRequest.TypeName, s_flowAddress,
            new SaveFlowInput("Check out", Steps: [new FlowStepInput(s_step.ToString("D"), "Check stock", "Stock is checked.", 0)]), "7");

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.RuleViolated);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveFlow_RetiredStep_IsRefusedAsARuleOfTheSteps()
    {
        // Arrange
        _harness.Services.Failure = new DesignerConflictException("A retired step cannot be changed.", DesignerConflictReason.StepRetired);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveFlowRequest.TypeName, s_flowAddress,
            new SaveFlowInput("Check out", Steps: [new FlowStepInput(s_step.ToString("D"), "Check stock", "Stock is checked.", 0)]), "7");

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.RuleViolated);
        await Assert.That(receipt.Field).IsEqualTo("input.steps");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveFlow_MissingDomain_IsRefusedAsNotFound()
    {
        // Arrange
        _harness.Services.Failure = new DesignerNotFoundException("The domain is unavailable.");

        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveFlowRequest.TypeName, s_flowAddress, new SaveFlowInput("Check out"));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.NotFound);
        await Assert.That(receipt.Message).IsEqualTo("The domain is unavailable.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task ReorderScenarios_StorageFailureAfterTheCommitWasTried_IsRefusedWithAnUnknownOutcome()
    {
        // Arrange
        _harness.Services.Failure = new DesignerStorageException("The storage stopped answering.", outcomeUnknown: true);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(ReorderScenariosRequest.TypeName, s_domain, new ReorderScenariosInput("", []));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.OutcomeUnknown);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Unknown);
        await Assert.That(receipt.Retry).IsEqualTo(RequestRetry.SameRequest);
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task CreateMember_StorageUnavailable_IsRefusedAsUnavailable()
    {
        // Arrange
        _harness.Services.Failure = new DesignerStorageException("The storage is unavailable.", outcomeUnknown: false);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(CreateMemberRequest.TypeName, s_concept,
            new CreateMemberInput("lines", new SaveConceptInput("Order line", "One product.", "Draft", "Entity")));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.StorageUnavailable);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
        await Assert.That(receipt.Retry).IsEqualTo(RequestRetry.Wait);
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveDomain_EditWithoutExpectedVersion_IsRefusedBeforeTheStore()
    {
        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveDomainRequest.TypeName, s_domain, new SaveDomainInput("Ordering", "Takes orders.", "Draft"));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.InvalidInput);
        await Assert.That(receipt.Field).IsEqualTo("preconditions.expectedVersion");
        await Assert.That(_harness.Store.Runs).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveField_CreateWithExpectedVersion_IsRefusedBeforeTheStore()
    {
        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveFieldRequest.TypeName, s_concept, new SaveFieldInput("Total", "Money", true), "1");

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.InvalidInput);
        await Assert.That(receipt.Field).IsEqualTo("preconditions.expectedVersion");
        await Assert.That(_harness.Store.Runs).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveConcept_ExpectedVersionThatIsNoNumber_IsRefusedBeforeTheStore()
    {
        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveConceptRequest.TypeName, s_concept, new SaveConceptInput("Order", "A request.", "Draft"), "v4");

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.InvalidInput);
        await Assert.That(receipt.Field).IsEqualTo("preconditions.expectedVersion");
        await Assert.That(_harness.Store.Runs).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveFlow_StepIdThatIsNoUuid_IsRefusedBeforeTheStore()
    {
        // Act
        RequestReceipt receipt = await _harness.RunAsync(SaveFlowRequest.TypeName, s_flowAddress,
            new SaveFlowInput("Check out", Steps: [new FlowStepInput("step-1", "Check stock", "Stock is checked.", 0)]));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.InvalidInput);
        await Assert.That(receipt.Field).IsEqualTo("input.steps[0].id");
        await Assert.That(_harness.Store.Runs).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RemoveField_WithoutExpectedVersion_IsRefusedByTheContract()
    {
        // Act
        RequestReceipt receipt = await _harness.RunAsync(RemoveFieldRequest.TypeName, s_field, new RemoveFieldInput());

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.InvalidInput);
        await Assert.That(receipt.Field).IsEqualTo("preconditions.expectedVersion");
        await Assert.That(_harness.Store.Runs).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task EditRequirement_ExpectedVersion_RewordsAtThatWordingVersion()
    {
        // Arrange
        _harness.Services.Answer = new RequirementDetail("REQ-7", "The clerk confirms within a day.", "b2c3");

        // Act
        RequestReceipt receipt = await _harness.RunAsync(EditRequirementRequest.TypeName, s_requirement,
            new EditRequirementInput("The clerk confirms within a day."), "a1f0");

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo(
            [Call("EditRequirementAsync", new EditRequirement(WorkspaceId, "req-7", "The clerk confirms within a day.", "a1f0"))]);
        await Assert.That(receipt.Effects).IsEquivalentTo([new RequestEffect("revised", DesignerAddress.OfRequirement(WorkspaceId, "REQ-7"), "a1f0", "b2c3")]);
        await Assert.That(receipt.Difference).IsEqualTo("Requirement REQ-7 reworded.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task EditRequirement_WithoutExpectedVersion_IsRefusedByTheContract()
    {
        // Act
        RequestReceipt receipt = await _harness.RunAsync(EditRequirementRequest.TypeName, s_requirement, new EditRequirementInput("New wording."));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.InvalidInput);
        await Assert.That(receipt.Field).IsEqualTo("preconditions.expectedVersion");
        await Assert.That(_harness.Store.Runs).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task EditRequirement_WordingChanged_IsRefusedAsAChangedHead()
    {
        // Arrange
        _harness.Services.Failure = new DesignerConflictException("The reviewed wording changed. Reload it before continuing.");

        // Act
        RequestReceipt receipt = await _harness.RunAsync(EditRequirementRequest.TypeName, s_requirement, new EditRequirementInput("New wording."), "a1f0");

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.HeadChanged);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
        await Assert.That(receipt.Message).IsEqualTo("The reviewed wording changed. Reload it before continuing.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task LinkRequirement_ExistingRequirement_LinksTheStepAndNamesTheLinkWithTheWordingVersion()
    {
        // Arrange
        _harness.Services.Answer = new StepRequirementLinkReceipt(s_step, new RequirementDetail("REQ-7", "Orders are confirmed.", "c4d5"));
        _harness.Services.Requirements = [new RequirementDetail("REQ-7", "Orders are confirmed.", "c4d5")];

        // Act
        RequestReceipt receipt = await _harness.RunAsync(LinkRequirementRequest.TypeName, s_requirement,
            new LinkRequirementInput(s_step.ToString("D"), "Orders are confirmed."));

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo(
            [Call("LinkRequirementAsync", new LinkStepRequirement(WorkspaceId, s_step, "req-7", "Orders are confirmed."))]);
        await Assert.That(receipt.Effects).IsEquivalentTo(
            [new RequestEffect("linked", DesignerAddress.OfRequirement(WorkspaceId, "REQ-7"), null, "c4d5") { Name = s_step.ToString("D") }]);
        await Assert.That(receipt.Difference).IsEqualTo($"Requirement REQ-7 applies to step {s_step:D}.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task LinkRequirement_NewRequirement_NamesTheLinkAndTheRequirementItMade()
    {
        // Arrange
        _harness.Services.Answer = new StepRequirementLinkReceipt(s_step, new RequirementDetail("REQ-7", "Orders are confirmed.", "c4d5"));
        _harness.Services.Requirements = [];
        string address = DesignerAddress.OfRequirement(WorkspaceId, "REQ-7");

        // Act
        RequestReceipt receipt = await _harness.RunAsync(LinkRequirementRequest.TypeName, s_requirement,
            new LinkRequirementInput(s_step.ToString("D"), "Orders are confirmed."));

        // Assert
        await Assert.That(receipt.Effects).IsEquivalentTo(
            [new RequestEffect("linked", address, null, "c4d5") { Name = s_step.ToString("D") }, new RequestEffect("created", address, null, "c4d5")],
            CollectionOrdering.Matching);
        await Assert.That(receipt.Difference).IsEqualTo($"Requirement REQ-7 created and applies to step {s_step:D}.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task LinkRequirement_TargetInLowerAndUpperCase_IsOneTargetWithOneFingerprint()
    {
        // Arrange
        _harness.Services.Answer = new StepRequirementLinkReceipt(s_step, new RequirementDetail("REQ-7", "Orders are confirmed.", "c4d5"));
        _harness.Services.Requirements = [new RequirementDetail("REQ-7", "Orders are confirmed.", "c4d5")];
        await _harness.RunAsync(LinkRequirementRequest.TypeName, s_requirement, new LinkRequirementInput(s_step.ToString("D")));

        // Act
        await _harness.RunAsync(LinkRequirementRequest.TypeName, DesignerAddress.OfRequirement(WorkspaceId, "REQ-7"),
            new LinkRequirementInput(s_step.ToString("D")));

        // Assert
        await Assert.That(_harness.Store.Entries.Select(entry => entry.Target))
            .IsEquivalentTo([DesignerAddress.OfRequirement(WorkspaceId, "REQ-7"), DesignerAddress.OfRequirement(WorkspaceId, "REQ-7")]);
        await Assert.That(_harness.Store.Entries[1].Fingerprint).IsEqualTo(_harness.Store.Entries[0].Fingerprint);
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task LinkRequirement_StepIdThatIsNoUuid_IsRefusedBeforeTheStore()
    {
        // Act
        RequestReceipt receipt = await _harness.RunAsync(LinkRequirementRequest.TypeName, s_requirement, new LinkRequirementInput("step-1"));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.InvalidInput);
        await Assert.That(receipt.Field).IsEqualTo("input.stepId");
        await Assert.That(_harness.Store.Runs).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task LinkRequirement_MissingStep_IsRefusedAsNotFound()
    {
        // Arrange
        _harness.Services.Failure = new DesignerNotFoundException("The step is unavailable.");

        // Act
        RequestReceipt receipt = await _harness.RunAsync(LinkRequirementRequest.TypeName, s_requirement, new LinkRequirementInput(s_step.ToString("D")));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.NotFound);
        await Assert.That(receipt.Message).IsEqualTo("The step is unavailable.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task UnlinkRequirement_ActiveLink_UnlinksTheStepAndKeepsTheReason()
    {
        // Arrange
        _harness.Services.Answer = true;
        _harness.Services.Requirements = [new RequirementDetail("REQ-7", "Orders are confirmed.", "c4d5")];

        // Act
        RequestReceipt receipt = await _harness.RunAsync(UnlinkRequirementRequest.TypeName, s_requirement,
            new UnlinkRequirementInput(s_parent.ToString("D"), "The step no longer confirms orders."));

        // Assert
        await Assert.That(_harness.Services.Calls).IsEquivalentTo([Call("UnlinkRequirementAsync", WorkspaceId, s_parent, "req-7")]);
        await Assert.That(receipt.Effects).IsEquivalentTo(
            [new RequestEffect("unlinked", DesignerAddress.OfRequirement(WorkspaceId, "REQ-7"), null, "c4d5") { Name = s_parent.ToString("D") }]);
        await Assert.That(receipt.Difference).IsEqualTo($"Requirement REQ-7 unlinked from step {s_parent:D}. Reason: The step no longer confirms orders.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task UnlinkRequirement_NoActiveLink_NamesNoEffectAndSaysNothingChanged()
    {
        // Arrange
        _harness.Services.Answer = false;

        // Act
        RequestReceipt receipt = await _harness.RunAsync(UnlinkRequirementRequest.TypeName, s_requirement,
            new UnlinkRequirementInput(s_parent.ToString("D"), "The step no longer confirms orders."));

        // Assert
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Applied);
        await Assert.That(receipt.Effects).IsEmpty();
        await Assert.That(receipt.Difference).IsEqualTo($"Nothing changed: requirement REQ-7 was not linked to step {s_parent:D}.");
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task UnlinkRequirement_EmptyStepId_IsRefusedBeforeTheStore()
    {
        // Act
        RequestReceipt receipt = await _harness.RunAsync(UnlinkRequirementRequest.TypeName, s_requirement, new UnlinkRequirementInput(""));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.InvalidInput);
        await Assert.That(receipt.Field).IsEqualTo("input.stepId");
        await Assert.That(_harness.Store.Runs).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task UnlinkRequirement_StorageUnavailable_IsRefusedAsUnavailable()
    {
        // Arrange
        _harness.Services.Failure = new DesignerStorageException("The storage is unavailable.", outcomeUnknown: false);

        // Act
        RequestReceipt receipt = await _harness.RunAsync(UnlinkRequirementRequest.TypeName, s_requirement, new UnlinkRequirementInput(s_step.ToString("D")));

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.StorageUnavailable);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
    }

    private static DomainModel Model(long version, params RelationshipDetail[] relationships) =>
        new(new DomainDetail(DomainId, WorkspaceId, "Ordering", "Takes orders.", "", "", "", "Draft", version), [], [], relationships);

    private static ProcessStepDetail Step(Guid id, Guid flow, string label) => new(id, flow, label, label + ".", 0, null, "w1");

    private static CreateScenarioInput Creation(bool? dryRun) => new(ScenarioId, "Accept an order", s_narrative,
        new CreateScenarioRootFlow("root", "Accept an order", [new ScenarioStepInput("check", "Check stock", "Stock is checked.", 0)],
            [new CreateScenarioSubprocess("pay", "root", "Take payment", 1, [new CreateScenarioSubprocessStep("charge", "Charge", "The card is charged.", 0)])]),
        [new ScenarioRequirementBinding("REQ-1", "check", "v1")], dryRun);

    private static ScenarioCreationPlan Plan() => new(WorkspaceId, DomainId, ScenarioId, "Accept an order", s_narrative,
        new ScenarioRootFlowInput("root", "Accept an order", [new ScenarioStepInput("check", "Check stock", "Stock is checked.", 0)],
            [new ScenarioSubprocessInput("pay", "root", "Take payment", 1, [new ScenarioStepInput("charge", "Charge", "The card is charged.", 0)])]),
        [new ScenarioRequirementBinding("REQ-1", "check", "v1")]);
}
