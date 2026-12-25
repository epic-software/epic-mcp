using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Modules.Designer.SchemaText;
using Epic.Requests;
using Scenario = Epic.Designer.Domain.Scenario;

namespace Epic.Modules.Designer.Requests;

/// <summary>
/// Builds the registry of the request types of Designer for one kind of installation, with the text a model reads
/// about each type.
/// </summary>
/// <remarks>
/// The request types come from the application layer, which holds no text for a model. The text of a field is the
/// text the Designer tools give the member of the same name, so a model reads the same rules at both doors. Each
/// version of a request type has a text of its own; a version without text here stops the composition of the module.
/// </remarks>
internal static class DesignerRequestCatalog
{
    private const string ExampleWorkspace = "9a8d0e88-16d9-4a3c-8d7a-5bd6ff26b902";
    private const string ExampleDomain = "DOM-6f1d2c3b-4a5e-4f60-8b7c-9d0e1f2a3b4c";
    private const string ExampleConcept = "CON-1b2c3d4e-5f60-4a7b-8c9d-0e1f2a3b4c5d";
    private const string ExampleLine = "CON-7a8b9c0d-1e2f-4a3b-9c4d-5e6f7a8b9c0d";
    private const string ExampleField = "FIELD-2c3d4e5f-6a7b-4c8d-9e0f-1a2b3c4d5e6f";
    private const string ExampleScenario = "accept-order";
    private const string ExampleFlow = "3d4e5f6a-7b8c-4d9e-8f0a-1b2c3d4e5f6a";
    private const string ExampleStep = "4e5f6a7b-8c9d-4e0f-9a1b-2c3d4e5f6a7b";
    private const string ExampleRequirement = "REQ-01";
    private const string ExampleWordingVersion = "5f2b51ca2fdc5baa31ec02e002f69aec4a3d1d3ef34e1a1b2c3d4e5f6a7b8c9d";
    private const string ExampleSource = "5f6a7b8c-9d0e-4f1a-8b2c-3d4e5f6a7b8c";
    private const string ExampleReference = "6a7b8c9d-0e1f-4a2b-9c3d-4e5f6a7b8c9d";
    private const string ExampleCommit = "0123456789abcdef0123456789abcdef01234567";
    private const string Draft = "Draft";

    private const string LinkDoes =
        "Stores the work item as the sender states it, and links it. Reported by the sender; the host checks no provider. Linking the same item again keeps one link " +
        "and takes the title sent. Every link of the item in the workspace shows that title, and the effect says when others changed. It names " +
        "the reference ID that unlinks the item.";

    private const string UnlinkDoes =
        "Removes the link. The work item itself is not changed. Unlinking an item that is not linked changes nothing, and the receipt says so.";

    private static readonly Guid s_workspace = new(ExampleWorkspace);

    /// <summary>
    /// Gets the text of each version of each request type of Designer, by the name and the version of the type.
    /// </summary>
    internal static IReadOnlyDictionary<(string Type, int Version), RequestText> Texts { get; } = new Dictionary<(string Type, int Version), RequestText>
    {
        [(SaveDomainRequest.TypeName, 1)] = new(
            Phrase: "save a context definition",
            Summary: "Creates a context definition (domain) in a workspace, or edits one at the version you read.",
            Does: "Creates a context definition when the target is a workspace, and edits it when the target is the context. " +
                "An edit is refused when the context changed since you read it.",
            Target: "Address of the workspace to create the context in, or of the context to edit.",
            Example: new(new("6a0b1c2d-3e4f-4a5b-8c6d-7e8f9a0b1c2d"), DesignerAddress.OfWorkspace(s_workspace),
                new SaveDomainInput("Ordering", "Takes and fulfils customer orders.", Draft)))
        {
            Fields = Definitions().From(typeof(SaveDomainInput), typeof(DomainInput)).ToFields(),
            Preconditions = new Dictionary<string, string>
            {
                [DesignerRequestTypes.ExpectedVersion] = "Version of the context from the latest read. " +
                    "Required when editing; omit when creating."
            }
        },
        [(SaveConceptRequest.TypeName, 1)] = new(
            Phrase: "save a concept",
            Summary: "Creates a concept in a context definition, or edits one at the version you read.",
            Does: "Creates a concept when the target is a context, and edits it when the target is the concept. An edit is refused " +
                "when the concept changed since you read it. To create a concept owned by another, use designer.create_member.",
            Target: "Address of the context to create the concept in, or of the concept to edit.",
            Example: new(new("7b1c2d3e-4f5a-4b6c-9d7e-8f9a0b1c2d3e"), DesignerAddress.OfDomain(s_workspace, ExampleDomain),
                new SaveConceptInput("Order", "A customer's request to buy products.", Draft, "AggregateRoot")))
        {
            Fields = Definitions().From(typeof(SaveConceptInput), typeof(ConceptInput)).ToFields(),
            Preconditions = new Dictionary<string, string>
            {
                [DesignerRequestTypes.ExpectedVersion] = "Version of the concept from the latest read. Required when editing; omit when creating."
            }
        },
        [(CreateMemberRequest.TypeName, 1)] = new(
            Phrase: "create a contained concept",
            Summary: "Creates a concept and a Contains relationship from the target concept to it, in one step.",
            Does: "Creates a new concept and a Contains relationship from the target concept to it, in one step. Refused when the " +
                "role is taken on the target concept or the kinds do not allow the containment.",
            Target: "Address of the classified concept that will contain the new one.",
            Example: new(new("8c2d3e4f-5a6b-4c7d-8e8f-9a0b1c2d3e4f"), DesignerAddress.OfConcept(s_workspace, ExampleDomain, ExampleConcept),
                new CreateMemberInput("lines", new SaveConceptInput("Order line", "One product and its quantity in an order.", Draft, "Entity"))))
        {
            Fields = Definitions().From(typeof(SaveConceptInput), typeof(ConceptInput), "concept")
                .With("role", "Name of the containing role on the source concept, such as lines; at most 120 characters and not yet used on that concept.")
                .With("concept", "The authored details of the new concept. Its kind must be Entity or ValueObject.")
                .ToFields()
        },
        [(SaveFieldRequest.TypeName, 1)] = new(
            Phrase: "save a field",
            Summary: "Creates a field of a concept, or edits one at the version you read.",
            Does: "Creates a field when the target is a concept, and edits it when the target is the field. An edit is refused when " +
                "the field changed since you read it.",
            Target: "Address of the concept to create the field in, or of the field to edit.",
            Example: new(new("9d3e4f5a-6b7c-4d8e-9f0a-0b1c2d3e4f5a"), DesignerAddress.OfConcept(s_workspace, ExampleDomain, ExampleConcept),
                new SaveFieldInput("Total", "Money", true)))
        {
            Fields = Definitions().From(typeof(SaveFieldInput), typeof(FieldInput)).ToFields(),
            Preconditions = new Dictionary<string, string>
            {
                [DesignerRequestTypes.ExpectedVersion] = "Version of the field from the latest read. Required when editing; omit when creating."
            }
        },
        [(RemoveFieldRequest.TypeName, 1)] = new(
            Phrase: "remove a field",
            Summary: "Removes a field of a concept at the version you read.",
            Does: "Removes a field of a concept. Refused when the field changed since you read it.",
            Target: "Address of the field.",
            Example: new(new("0e4f5a6b-7c8d-4e9f-8a0b-1c2d3e4f5a6b"), DesignerAddress.OfField(s_workspace, ExampleDomain, ExampleConcept, ExampleField),
                new RemoveFieldInput())
            {
                Preconditions = new Dictionary<string, string> { [DesignerRequestTypes.ExpectedVersion] = "3" }
            })
        {
            Fields = new Dictionary<string, string> { ["reason"] = "Why the field goes, in one sentence, for the receipt. Omit for none." },
            Preconditions = new Dictionary<string, string>
            {
                [DesignerRequestTypes.ExpectedVersion] = "Current version of the field, from the latest read. A different version is refused as a stale edit."
            }
        },
        [(SaveRelationshipRequest.TypeName, 1)] = new(
            Phrase: "save a relationship",
            Summary: "Saves the relationship at a role of a concept: takes a free role, or replaces the relationship at the version you read.",
            Does: "Saves the relationship at a role of the source concept. Without expectedVersion the role must be free; with it, " +
                "the relationship at the role is replaced when it still has that version.",
            Target: "Address of the relationship: the context, the source concept and the role, at most 120 characters.",
            Example: new(new("1f5a6b7c-8d9e-4f0a-9b1c-2d3e4f5a6b7c"), DesignerAddress.OfRelationship(s_workspace, ExampleDomain, ExampleConcept, "customer"),
                new SaveRelationshipInput(ExampleLine, "References")))
        {
            Fields = new Dictionary<string, string>
            {
                ["targetId"] = "ID of the concept the role points to, from designer_catalog or designer_read.",
                ["kind"] = "Contains when the source owns the target (both classified, target an Entity or ValueObject), References when it only points to it."
            },
            Preconditions = new Dictionary<string, string>
            {
                [DesignerRequestTypes.ExpectedVersion] = "Current version of the relationship at this role, from the latest read. Omit when the role is free."
            }
        },
        [(RemoveRelationshipRequest.TypeName, 1)] = new(
            Phrase: "remove a relationship",
            Summary: "Removes the relationship at a role of a concept at the version you read. Both concepts stay.",
            Does: "Removes a role from the source concept. Both concepts stay. Refused when the relationship changed since you read it.",
            Target: "Address of the relationship: the context, the source concept and the role.",
            Example: new(new("2a6b7c8d-9e0f-4a1b-8c2d-3e4f5a6b7c8d"), DesignerAddress.OfRelationship(s_workspace, ExampleDomain, ExampleConcept, "customer"),
                new RemoveRelationshipInput())
            {
                Preconditions = new Dictionary<string, string> { [DesignerRequestTypes.ExpectedVersion] = "2" }
            })
        {
            Fields = new Dictionary<string, string> { ["reason"] = "Why the relationship goes, in one sentence, for the receipt. Omit for none." },
            Preconditions = new Dictionary<string, string>
            {
                [DesignerRequestTypes.ExpectedVersion] = "Current version of the relationship, from the latest read. A different version is refused as a stale edit."
            }
        },
        [(CreateScenarioRequest.TypeName, 1)] = new(
            Phrase: "create a scenario",
            Summary: "Creates one catalogue scenario with its root flow, subprocesses, steps and links to existing requirements, or previews it.",
            Does: "Creates exactly one new catalogue scenario with its supplied root flow, subprocesses, steps and links to existing " +
                "requirements, together. An existing scenario ID is refused. With dryRun it checks the scenario and says what it " +
                "would create, and stores nothing. The receipt names each flow and step by the reference of the plan, with its address.",
            Target: "Address of the context to create the scenario in.",
            Example: new(new("3b7c8d9e-0f1a-4b2c-9d3e-4f5a6b7c8d9e"), DesignerAddress.OfDomain(s_workspace, ExampleDomain),
                new CreateScenarioInput(ExampleScenario, "Accept an order", Narrative(),
                    new CreateScenarioRootFlow("root", "Accept an order", [new ScenarioStepInput("check", "Check stock", "The clerk checks that every product is in stock.", 0)]))))
        {
            Fields = Processes().From(typeof(CreateScenarioInput), typeof(ScenarioCreationPlan))
                .From(typeof(CreateScenarioRootFlow), typeof(ScenarioRootFlowInput), "rootFlow")
                .From(typeof(CreateScenarioSubprocess), typeof(ScenarioSubprocessInput), "rootFlow.subprocesses[]")
                .From(typeof(CreateScenarioSubprocessStep), typeof(ScenarioStepInput), "rootFlow.subprocesses[].steps[]")
                .With("id", $"New stable scenario ID chosen by the author, at most {Scenario.MaximumIdLength} characters. " +
                    "Check the scenarios of the context with designer_read.")
                .With("narrative", "Authored purpose, starting facts, interaction, outcomes, open questions and catalogue placement. " +
                    "Use the section and positions from designer_read.")
                .With("requirementLinks[].requirementId", "ID of an existing shared requirement, from designer_catalog or designer_read.")
                .With("requirementLinks[].expectedDescriptionVersion", "Wording version from designer_read. " +
                    "For a reviewed binding, copy the version the person reviewed. Omit for a link made by ID alone.")
                .With("dryRun", "True checks the scenario and answers what would be created, without storing anything. Omit to create it; " +
                    "false is refused. A dry run uses its own requestId.")
                .ToFields()
        },
        [(SaveScenarioRequest.TypeName, 1)] = new(
            Phrase: "save a scenario",
            Summary: "Saves the title and narrative of one catalogue scenario: creates it, or edits it at the version you read.",
            Does: "Saves the title and narrative of the scenario at the target. Without expectedVersion the scenario must be new; " +
                "with it, the scenario is edited when it still has that version. For a new scenario with steps and requirement " +
                "links, use designer.create_scenario. Supply an unused flow ID to create and attach an empty root.",
            Target: $"Address of the scenario: the context and the stable scenario ID chosen by the author, such as accept-order, at most {Scenario.MaximumIdLength} characters.",
            Example: new(new("4c8d9e0f-1a2b-4c3d-8e4f-5a6b7c8d9e0f"), DesignerAddress.OfScenario(s_workspace, ExampleDomain, ExampleScenario),
                new SaveScenarioInput("Accept an order", Narrative()))
            {
                Preconditions = new Dictionary<string, string> { [DesignerRequestTypes.ExpectedVersion] = "4" }
            })
        {
            Fields = Processes().From(typeof(SaveScenarioInput), typeof(SaveScenario)).ToFields(),
            Preconditions = new Dictionary<string, string>
            {
                [DesignerRequestTypes.ExpectedVersion] = "Version of the scenario from the latest read. Required when editing; omit when creating."
            }
        },
        [(ReorderScenariosRequest.TypeName, 1)] = new(
            Phrase: "reorder scenarios",
            Summary: "Saves the scenario order of one section of the catalogue of a context.",
            Does: "Saves the scenario order for one section. Give each scenario of the section with its current version, and keep " +
                "grouped scenarios together. Refused when a scenario changed since you read it.",
            Target: "Address of the context.",
            Example: new(new("5d9e0f1a-2b3c-4d4e-9f5a-6b7c8d9e0f1a"), DesignerAddress.OfDomain(s_workspace, ExampleDomain),
                new ReorderScenariosInput("Sales", [new ScenarioOrderItem("take-payment", 2), new ScenarioOrderItem(ExampleScenario, 4)])))
        {
            Fields = Processes().From(typeof(ReorderScenariosInput), typeof(ReorderScenarios))
                .With("order[].id", "Scenario ID, from designer_catalog or designer_read.")
                .With("order[].expectedVersion", "Version of the scenario from the latest read.")
                .ToFields()
        },
        [(SetScenarioFlowRequest.TypeName, 1)] = new(
            Phrase: "set a scenario's root flow",
            Summary: "Assigns an existing root flow to one scenario, or clears it, at the version you read.",
            Does: "Assigns an existing parentless root in the same context to the scenario, or clears the root reference. Refused " +
                "when the scenario changed since you read it. Use designer.save_flow to reparent a flow.",
            Target: "Address of the scenario.",
            Example: new(new("6e0f1a2b-3c4d-4e5f-8a6b-7c8d9e0f1a2b"), DesignerAddress.OfScenario(s_workspace, ExampleDomain, ExampleScenario),
                new SetScenarioFlowInput(ExampleFlow))
            {
                Preconditions = new Dictionary<string, string> { [DesignerRequestTypes.ExpectedVersion] = "4" }
            })
        {
            Fields = new Dictionary<string, string>
            {
                ["processFlowId"] = "ID of a root flow of the same context, from designer_catalog or designer_read. Omit to clear the scenario's flow."
            },
            Preconditions = new Dictionary<string, string>
            {
                [DesignerRequestTypes.ExpectedVersion] = "Version of the scenario from the latest read."
            }
        },
        [(SaveFlowRequest.TypeName, 1)] = new(
            Phrase: "save a process flow",
            Summary: "Creates or edits one flow and its supplied step and child-position edits.",
            Does: "Saves the flow at the target and its supplied step and child-position edits. Omitted steps stay as they are. " +
                "Active steps and direct child flows share the same positions. Without expectedVersion the flow must be new; with " +
                "it, the flow is edited when it still has that structure version. Supply the latest structure versions of affected " +
                "parents. This creates no catalogue scenario.",
            Target: "Address of the flow: the context and the flow ID (a UUID). A new UUID creates a flow.",
            Example: new(new("7f1a2b3c-4d5e-4f6a-9b7c-8d9e0f1a2b3c"), DesignerAddress.OfFlow(s_workspace, ExampleDomain, new(ExampleFlow)),
                new SaveFlowInput("Accept an order", Steps: [new FlowStepInput(ExampleStep, "Check stock", "The clerk checks that every product is in stock.", 0)])))
        {
            Fields = Processes().From(typeof(SaveFlowInput), typeof(SaveProcessFlow))
                .From(typeof(FlowStepInput), typeof(ProcessStepInput), "steps[]")
                .From(typeof(FlowChildPositionInput), typeof(ChildFlowPositionInput), "childPositions[]")
                .With("parentFlowId", "ID of the parent flow, from designer_catalog or designer_read. Omit for a root flow.")
                .With("childPositions[].id", "ID of a direct child flow, from designer_read.")
                .ToFields(),
            Preconditions = new Dictionary<string, string>
            {
                [DesignerRequestTypes.ExpectedVersion] = "Structure version of the flow from the latest read. Required when editing; omit when creating."
            }
        },
        [(EditRequirementRequest.TypeName, 1)] = new(
            Phrase: "edit a requirement's wording",
            Summary: "Edits the wording of a shared requirement at the wording version you read.",
            Does: "Edits shared requirement wording using the current wording version. The change applies to every step that uses " +
                "the requirement; earlier assessments are then marked as made against earlier wording. Refused when the wording " +
                "changed since you read it.",
            Target: "Address of the requirement: the workspace and the requirement ID from designer_catalog or designer_read.",
            Example: new(new("8a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d"), DesignerAddress.OfRequirement(s_workspace, ExampleRequirement),
                new EditRequirementInput("The clerk confirms the order within one working day."))
            {
                Preconditions = new Dictionary<string, string> { [DesignerRequestTypes.ExpectedVersion] = ExampleWordingVersion }
            })
        {
            Fields = Requirements().From(typeof(EditRequirementInput), typeof(EditRequirement)).ToFields(),
            Preconditions = new Dictionary<string, string>
            {
                [DesignerRequestTypes.ExpectedVersion] = "Wording version from the latest read: the descriptionVersion of the requirement."
            }
        },
        [(LinkRequirementRequest.TypeName, 1)] = new(
            Phrase: "link a requirement to a step",
            Summary: "Applies a shared requirement to one active step, or reactivates an earlier link.",
            Does: "Applies a shared requirement to one active step, or reactivates an earlier link. A new requirement ID with a " +
                "description creates the requirement in the same step. Refused when an existing ID is given other wording.",
            Target: "Address of the requirement: the workspace and the requirement ID, such as REQ-01, at most 200 characters; " +
                "letter case is ignored. An ID from designer_catalog or designer_read reuses that requirement.",
            Example: new(new("9b3c4d5e-6f7a-4b8c-9d0e-1f2a3b4c5d6e"), DesignerAddress.OfRequirement(s_workspace, ExampleRequirement),
                new LinkRequirementInput(ExampleStep, "The clerk confirms the order within two working days.")))
        {
            Fields = Requirements().From(typeof(LinkRequirementInput), typeof(LinkStepRequirement))
                .With("stepId", "ID of an active step, from designer_read.")
                .ToFields()
        },
        [(UnlinkRequirementRequest.TypeName, 1)] = new(
            Phrase: "unlink a requirement from a step",
            Summary: "Unlinks a shared requirement from one step while its implementation history stays.",
            Does: "Unlinks a requirement from one step while retaining its implementation history. The requirement stays. " +
                "Unlinking a link that is not active changes nothing.",
            Target: "Address of the requirement: the workspace and the requirement ID from designer_catalog or designer_read.",
            Example: new(new("0c4d5e6f-7a8b-4c9d-8e0f-2a3b4c5d6e7f"), DesignerAddress.OfRequirement(s_workspace, ExampleRequirement),
                new UnlinkRequirementInput(ExampleStep)))
        {
            Fields = new Dictionary<string, string>
            {
                ["stepId"] = "ID of the step, from designer_read.",
                ["reason"] = "Why the link goes, in one sentence, for the receipt. Omit for none."
            }
        },
        [(RegisterGitSourceRequest.TypeName, 1)] = new(
            Phrase: "register a Git source",
            Summary: "Registers a hosted repository as local Epic resolved it, or gives a registered one its current labels.",
            Does: "Stores a hosted repository by the provider's stable repository ID, as the sender states it. Reported by the sender; the host checks no provider. " +
                "Registering the same repository again keeps the source and its ID and takes the labels sent.",
            Target: "Address of the workspace.",
            Example: new(new("1d5e6f7a-8b9c-4d0e-8f1a-3b4c5d6e7f8a"), DesignerAddress.OfWorkspace(s_workspace),
                new RegisterGitSourceInput("GitHub", "https://github.com/", "https://github.com/contoso", "123456789", "contoso/orders", "orders")))
        {
            Fields = new Dictionary<string, string>
            {
                ["provider"] = "GitHub or AzureDevOps.",
                ["serviceUrl"] = "Base URL of the provider: https://github.com/ for GitHub, or https://dev.azure.com/your-organization for AzureDevOps.",
                ["organization"] = "Address of the owner at the provider: https://github.com/owner for GitHub, the service URL for AzureDevOps.",
                ["nativeRepositoryId"] = "The provider's stable ID of the repository, which identifies the source: a whole number at GitHub, a UUID at Azure DevOps.",
                ["repositoryLocator"] = "The repository as the provider names it: owner/repository at GitHub, project/repository at Azure DevOps. At most 400 characters.",
                ["repositoryName"] = "Name of the repository: the last part of the locator."
            }
        },
        [(RecordImplementationUpdateRequest.TypeName, 1)] = new(
            Phrase: "record implementation evidence",
            Summary: "Appends one complete assessment of a step requirement, as local Epic checked it at the provider.",
            Does: "Stores how far a step implements a linked requirement, with the code locations that support it. Reported by the sender; the host checks no provider. " +
                "The requestId is the ID of the assessment, and the " +
                "signed-in person is its author. Refused when the wording or the latest assessment changed since you read it.",
            Target: "Address of the scenario whose flows hold the step.",
            Example: new(new("2e6f7a8b-9c0d-4e1f-9a2b-4c5d6e7f8a9b"), DesignerAddress.OfScenario(s_workspace, ExampleDomain, ExampleScenario),
                new RecordImplementationUpdateInput(ExampleStep, ExampleRequirement, ExampleSource, "refs/heads/main", ExampleCommit,
                    "2026-01-31T09:30:00Z", ExampleWordingVersion, ExampleWordingVersion, ImplementationAssessment.Implemented,
                    "The order is confirmed on the same day.",
                    [new RecordedCodeInput("src/Orders/Confirm.cs", 12, 30, "Sends the confirmation.", ExampleCommit)])))
        {
            Fields = Evidence().From(typeof(RecordImplementationUpdateInput), typeof(RecordImplementationUpdate))
                .From(typeof(RecordedCodeInput), typeof(CodeLocationInput), "locations[]")
                .With("stepId", "ID of an active step in a flow of the scenario, from designer_read.")
                .With("requirementId", "ID of a requirement linked to the step.")
                .With("sourceId", "ID of the Git source on this host, from the receipt of designer.register_git_source.")
                .With("scannedHeadCommit", "Full commit ID of the branch head that was read at the provider.")
                .With("scannedAtUtc", "When the head was read, in UTC, such as 2026-01-31T09:30:00Z. At most 5 minutes later than the clock of the host.")
                .With("summary", "What was found, in plain words, at most 2,000 characters. Required.")
                .With("expectedLatestUpdateId", "ID of the latest assessment for this step, requirement, source and branch as read; omit when there is none.")
                .With("gaps", "What is still missing, at most 2,000 characters. Required for Partial; omit otherwise.")
                .With("locations[].explanation", "Why this code is evidence for the assessment, at most 2,000 characters. Required.")
                .With("locations[].lastChangedCommit", "Full ID of the last commit that changed the file at the inspected head.")
                .With("locations[].excerpt", "The exact text of the lines. Omit it to keep the source text away from this host; readers then see " +
                    "that it was left out. Empty text means that the lines are empty. All excerpts together hold at most 1 MiB.")
                .ToFields()
        },
        [(RedactImplementationUpdateRequest.TypeName, 1)] = new(
            Phrase: "remove source text from implementation evidence",
            Summary: "Removes the source text of one code location of an assessment, or of all of them.",
            Does: "Removes the excerpt; readers then see that the text was left out. It cannot be undone, and a repeat of the recording does not " +
                "bring the text back. The paths, line ranges, commits, explanations, summary and gaps stay and cannot be removed. The record of " +
                "requests keeps who removed the text and when. Copies that were read before, and backups of the host, are not reached.",
            Target: "Address of the assessment, from the receipt that recorded it.",
            Example: new(new("7d1e2f3a-4b5c-4d6e-8f7a-9b0c1d2e3f4a"), DesignerAddress.OfUpdate(s_workspace, new("2e6f7a8b-9c0d-4e1f-9a2b-4c5d6e7f8a9b")),
                new RedactImplementationUpdateInput(1, "The lines held an internal address.")))
        {
            Fields = new Dictionary<string, string>
            {
                ["location"] = "Place of the code location in the recorded order, from 1. Omit it to remove the text of every location.",
                ["reason"] = "Why the text goes, in at most 2,000 characters, for the receipt. Omit for none. Do not repeat the text here."
            }
        },
        [(LinkScenarioWorkItemRequest.TypeName, 1)] = new(
            Phrase: "link a work item to a scenario",
            Summary: "Links a work item to a scenario, as local Epic resolved it at the provider.",
            Does: LinkDoes,
            Target: "Address of the scenario.",
            Example: new(new("3f7a8b9c-0d1e-4f2a-8b3c-5d6e7f8a9b0c"), DesignerAddress.OfScenario(s_workspace, ExampleDomain, ExampleScenario),
                WorkItem()))
        {
            Fields = WorkItemFields()
        },
        [(UnlinkScenarioWorkItemRequest.TypeName, 1)] = new(
            Phrase: "unlink a work item from a scenario",
            Summary: "Removes the link of a scenario to a work item.",
            Does: UnlinkDoes,
            Target: "Address of the scenario.",
            Example: new(new("4a8b9c0d-1e2f-4a3b-9c4d-6e7f8a9b0c1d"), DesignerAddress.OfScenario(s_workspace, ExampleDomain, ExampleScenario),
                new UnlinkWorkItemInput(ExampleReference)))
        {
            Fields = UnlinkFields()
        },
        [(LinkRequirementWorkItemRequest.TypeName, 1)] = new(
            Phrase: "link a work item to a requirement",
            Summary: "Links a work item to a shared requirement, across all its step uses, as local Epic resolved it at the provider.",
            Does: LinkDoes,
            Target: "Address of the requirement: the workspace and the requirement ID from designer_catalog or designer_read.",
            Example: new(new("5b9c0d1e-2f3a-4b4c-8d5e-7f8a9b0c1d2e"), DesignerAddress.OfRequirement(s_workspace, ExampleRequirement), WorkItem()))
        {
            Fields = WorkItemFields()
        },
        [(UnlinkRequirementWorkItemRequest.TypeName, 1)] = new(
            Phrase: "unlink a work item from a requirement",
            Summary: "Removes the link of a shared requirement to a work item.",
            Does: UnlinkDoes,
            Target: "Address of the requirement: the workspace and the requirement ID from designer_catalog or designer_read.",
            Example: new(new("6c0d1e2f-3a4b-4c5d-9e6f-8a9b0c1d2e3f"), DesignerAddress.OfRequirement(s_workspace, ExampleRequirement),
                new UnlinkWorkItemInput(ExampleReference)))
        {
            Fields = UnlinkFields()
        }
    };

    /// <summary>
    /// Builds the registry for a kind of installation.
    /// </summary>
    /// <param name="kind">The kind of installation that the module is composed in.</param>
    /// <param name="evidence">Whether the storage of a shared host keeps the evidence and work-item links that PCs record.</param>
    /// <returns>The request types that the kind offers, with their contracts.</returns>
    /// <exception cref="InvalidOperationException">
    /// A request type of Designer has no text here, its text does not fit it, or it does not complete in one commit.
    /// </exception>
    internal static RequestRegistry<DesignerRequestOperations> Create(InstallationKind kind, bool evidence = false) =>
        Create(kind, evidence ? [.. DesignerRequestTypes.All, .. DesignerRequestTypes.Evidence] : DesignerRequestTypes.All, Texts);

    /// <summary>
    /// Builds the registry for a kind of installation from request types and their texts.
    /// </summary>
    /// <param name="kind">The kind of installation that the module is composed in.</param>
    /// <param name="types">Every version of every request type that is served, in the order a caller reads them.</param>
    /// <param name="texts">The text of each version, by the name and the version of the type.</param>
    /// <returns>The request types that the kind offers, with their contracts.</returns>
    /// <exception cref="InvalidOperationException">
    /// A version has no text, its text does not fit it, or it does not complete in one commit.
    /// </exception>
    internal static RequestRegistry<DesignerRequestOperations> Create(InstallationKind kind,
        IEnumerable<RequestType<DesignerRequestOperations>> types, IReadOnlyDictionary<(string Type, int Version), RequestText> texts) =>
        new(DesignerRequestTypes.Module, kind,
            types.Select(type => new RequestRegistration<DesignerRequestOperations>(InOneCommit(type), TextOf(type, texts))));

    // A receipt says that a repeat is safe because each request commits once.
    private static RequestType<DesignerRequestOperations> InOneCommit(RequestType<DesignerRequestOperations> type) =>
        type.Completion == RequestCompletion.InOneCommit
            ? type
            : throw new InvalidOperationException($"The request type '{type.Name}' does not complete in one commit.");

    private static RequestText TextOf(RequestType<DesignerRequestOperations> type, IReadOnlyDictionary<(string Type, int Version), RequestText> texts) =>
        texts.TryGetValue((type.Name, type.Version), out RequestText? text)
            ? text
            : throw new InvalidOperationException($"Version {type.Version} of the request type '{type.Name}' has no text for a model.");

    // A contract has no null: an optional field is left out. The older tools take null for the same members, so their
    // texts say so, and these texts take their place for a request.
    private static RequestFieldTexts Definitions() => new RequestFieldTexts(DefinitionsSchemaText.Descriptions)
        .Instead(typeof(DomainInput), nameof(DomainInput.Scope), "What the context covers. Omit for none.")
        .Instead(typeof(DomainInput), nameof(DomainInput.Exclusions), "What the context deliberately leaves out. Omit for none.")
        .Instead(typeof(DomainInput), nameof(DomainInput.Notes), "Free notes for readers. Omit for none.")
        .Instead(typeof(ConceptInput), nameof(ConceptInput.Notes), "Free notes for readers. Omit for none.")
        .Instead(typeof(ConceptInput), nameof(ConceptInput.Kind), "Classification of the concept: exactly AggregateRoot, Entity or ValueObject. " +
            "Omit to leave it unclassified; only a classified concept can contain others.")
        .Instead(typeof(FieldInput), nameof(FieldInput.Notes), "Free notes for readers. Omit for none.");

    private static RequestFieldTexts Evidence() => new(ImplementationEvidenceSchemaText.Descriptions);

    private static WorkItemInput WorkItem() => new("AzureDevOps", "https://dev.azure.com/contoso", "42", "42", "Confirm orders on the same day",
        "https://dev.azure.com/contoso/Orders/_workitems/edit/42", "contoso");

    private static Dictionary<string, string> WorkItemFields() => new()
    {
        ["provider"] = "AzureDevOps.",
        ["serviceUrl"] = "Base URL of the provider: https://dev.azure.com/your-organization.",
        ["externalId"] = "The provider's ID of the work item, which identifies it: a positive whole number.",
        ["displayKey"] = "Short key a person recognizes the work item by: its ID, with or without a # before it.",
        ["title"] = "Title of the work item at this moment, at most 400 characters. Readers see it with the time of the link.",
        ["url"] = "Web address of the work item: https://dev.azure.com/your-organization/project/_workitems/edit/ID.",
        ["organization"] = "Name of the organization at the provider, as in the service URL."
    };

    private static Dictionary<string, string> UnlinkFields() => new()
    {
        ["referenceId"] = "Reference ID of the link, from the receipt that linked it.",
        ["reason"] = "Why the link goes, in at most 2,000 characters, for the receipt. Omit for none."
    };

    private static RequestFieldTexts Requirements() => new(RequirementsSchemaText.Descriptions);

    private static RequestFieldTexts Processes() => new RequestFieldTexts(WorkflowsSchemaText.Descriptions, ScenarioCreationSchemaText.Descriptions)
        .Instead(typeof(ScenarioOutcome), nameof(ScenarioOutcome.Unresolved), "A decision about this alternative that is still open. Omit when none is.")
        .Instead(typeof(ScenarioNarrative), nameof(ScenarioNarrative.Placement), "Where the scenario appears in the catalogue. Omit to leave it unfiled.")
        .Instead(typeof(ScenarioNarrative), nameof(ScenarioNarrative.ProcessDiagram), "Mermaid flowchart source for the decision paths. Omit for none.")
        // The member is required in a request, so a placement without a group sends an empty text.
        .Instead(typeof(ScenarioPlacement), nameof(ScenarioPlacement.Group),
            "Group inside the section, at most 200 characters; empty text for none. A group needs a named section.")
        .Instead(typeof(SaveProcessFlow), nameof(SaveProcessFlow.Position),
            "Position among the parent's steps and child flows, from 0. Omit for a root flow. Positions under one parent are distinct.")
        .Instead(typeof(SaveProcessFlow), nameof(SaveProcessFlow.Steps),
            "Steps to create, edit or retire in this flow; steps not listed stay as they are. Omit to change no step.")
        .Instead(typeof(SaveProcessFlow), nameof(SaveProcessFlow.ChildPositions),
            "New positions for direct child flows; children not listed keep theirs. Omit to move none.");

    private static ScenarioNarrative Narrative() => new(
        "Turns a customer's request into a confirmed order.",
        new ScenarioStartingFacts(["The customer has an account."], []),
        new ScenarioInteraction("Sales clerk", "A customer sends an order.", ["Product list"], ["Check stock", "Confirm the order"]),
        ["The order is confirmed."],
        [],
        [],
        "",
        new ScenarioPlacement("Sales", "", 0, 1));
}
