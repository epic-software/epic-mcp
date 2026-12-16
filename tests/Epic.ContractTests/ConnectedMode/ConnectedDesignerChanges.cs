using Epic.Designer.Contracts;
using Epic.Designer.Requests;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Makes a series of changes through the remote services of a PC and keeps, for each, what the remote service returned
/// and what the local service of the host answers for the same thing right after it.
/// </summary>
internal static class ConnectedDesignerChanges
{
    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;
    private static readonly Guid s_billingFlow = new("72000000-0000-0000-0000-000000000001");
    private static readonly Guid s_billingStep = new("72000000-0000-0000-0000-000000000002");
    private static readonly Guid s_creationKey = new("72000000-0000-0000-0000-000000000003");

    /// <summary>
    /// Saves a domain and edits it, saves two concepts, a field and a relationship, saves a flow, links and rewords a
    /// requirement, creates a scenario with a root flow, saves a second scenario, reorders the section, sets the flow of
    /// a scenario and edits a flow.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <param name="cancellationToken">Ends the changes.</param>
    /// <returns>For each change in order: the request type it sends, what the remote service returned and what the host reads.</returns>
    internal static async Task<IReadOnlyList<(string Type, string Returned, string Expected)>> ApplyAsync(ConnectedDesignerHost host,
        CancellationToken cancellationToken)
    {
        var changes = new List<(string, string, string)>();
        IDesignerDefinitions definitions = host.Remote<IDesignerDefinitions>();
        IDesignerProcesses processes = host.Remote<IDesignerProcesses>();
        IDesignerRequirements requirements = host.Remote<IDesignerRequirements>();
        IDesignerDefinitions localDefinitions = host.Local<IDesignerDefinitions>();
        IDesignerProcesses localProcesses = host.Local<IDesignerProcesses>();
        IDesignerRequirements localRequirements = host.Local<IDesignerRequirements>();

        async Task<T> Change<T>(string type, Func<Task<T>> remote, Func<T, Task<object>> local) where T : notnull
        {
            T returned = await remote();
            changes.Add((type, ConnectedDesignerModel.Json(returned), ConnectedDesignerModel.Json(await local(returned))));
            return returned;
        }

        async Task<object> Domain(string domainId) => (await localDefinitions.ReadDomainAsync(s_workspace, domainId, cancellationToken)).Domain;
        Task<DomainModel> Model(string domainId) => localDefinitions.ReadDomainAsync(s_workspace, domainId, cancellationToken);
        async Task<object> Scenario(string domainId, string id) =>
            (await localProcesses.ListScenariosAsync(s_workspace, domainId, cancellationToken)).Single(scenario => scenario.Id == id);
        async Task<object> Requirement(string id) =>
            (await localRequirements.ListRequirementsAsync(s_workspace, cancellationToken)).Single(requirement => requirement.Id == id);
        async Task<object> Flow(string domainId, Guid id) => await localProcesses.ReadFlowAsync(s_workspace, domainId, id, cancellationToken);

        DomainDetail created = await Change(SaveDomainRequest.TypeName,
            () => definitions.SaveDomainAsync(s_workspace, null, new("Billing", "Bills customers.", null, null, null, "Draft"), cancellationToken),
            saved => Domain(saved.Id));
        string domain = created.Id;
        _ = await Change(SaveDomainRequest.TypeName,
            () => definitions.SaveDomainAsync(s_workspace, domain, new("Billing", "Bills customers.", "Invoices", null, null, "Approved", created.Version),
                cancellationToken),
            _ => Domain(domain));
        ConceptDetail invoice = await Change(SaveConceptRequest.TypeName,
            () => definitions.SaveConceptAsync(s_workspace, domain, null, new("Invoice", "What a customer owes.", "AggregateRoot", null, "Draft"),
                cancellationToken),
            async saved => (await Model(domain)).Concepts.Single(concept => concept.Id == saved.Id));
        ConceptDetail customer = await Change(SaveConceptRequest.TypeName,
            () => definitions.SaveConceptAsync(s_workspace, domain, null, new("Customer", "Somebody who pays.", "AggregateRoot", null, "Draft"),
                cancellationToken),
            async saved => (await Model(domain)).Concepts.Single(concept => concept.Id == saved.Id));
        _ = await Change(SaveFieldRequest.TypeName,
            () => definitions.SaveFieldAsync(s_workspace, domain, invoice.Id, null, new("Amount", "Money", true, null), cancellationToken),
            async saved => (await Model(domain)).Fields.Single(field => field.Id == saved.Id));
        _ = await Change(SaveRelationshipRequest.TypeName,
            () => definitions.SaveRelationshipAsync(s_workspace, domain, invoice.Id, "payer", customer.Id, "References", null, cancellationToken),
            async _ => (await Model(domain)).Relationships.Single(relationship => relationship.Role == "payer"));
        _ = await Change(SaveFlowRequest.TypeName,
            () => processes.SaveFlowAsync(new(s_workspace, domain, s_billingFlow, "Send an invoice", null, null,
                Steps: [new(s_billingStep, "Send", "Send the invoice to the customer", 0)]), cancellationToken),
            _ => Flow(domain, s_billingFlow));
        _ = await Change(LinkRequirementRequest.TypeName,
            () => requirements.LinkRequirementAsync(new(s_workspace, s_billingStep, "req-send", "Send every invoice."), cancellationToken),
            async linked => new StepRequirementLinkReceipt(s_billingStep, (RequirementDetail)await Requirement(linked.Requirement.Id)));
        string wording = (await requirements.ListRequirementsAsync(s_workspace, cancellationToken)).Single().DescriptionVersion;
        RequirementDetail reworded = await Change(EditRequirementRequest.TypeName,
            () => requirements.EditRequirementAsync(new(s_workspace, "REQ-SEND", "Send every invoice on the day.", wording), cancellationToken),
            saved => Requirement(saved.Id));
        ScenarioCreationPlan plan = ConnectedDesignerModel.Plan(domain, "send-invoice", reworded.Id, reworded.DescriptionVersion, 0);
        ScenarioCreationReceipt scenario = await Change(CreateScenarioRequest.TypeName,
            () => host.Remote<IDesignerScenarioCreation>().CreateAsync(plan, s_creationKey, cancellationToken),
            // The host keeps the receipt of a creation, and the local service answers it again for the same key and plan.
            async _ => await host.Local<IDesignerScenarioCreation>().CreateAsync(plan, s_creationKey, cancellationToken));
        ScenarioDetail second = await Change(SaveScenarioRequest.TypeName,
            () => processes.SaveScenarioAsync(new(s_workspace, domain, "chase-payment", "Chase a payment", ConnectedDesignerModel.Narrative(1, null)),
                cancellationToken),
            saved => Scenario(domain, saved.Id));
        _ = await Change(ReorderScenariosRequest.TypeName,
            () => processes.ReorderScenariosAsync(new(s_workspace, domain, "Sales",
                [new(second.Id, second.Version), new(scenario.Scenario.Id, scenario.Scenario.Version)]), cancellationToken),
            async _ => (await localProcesses.ListScenariosAsync(s_workspace, domain, cancellationToken)).OrderBy(item => item.Narrative.Placement!.Position)
                .ToArray());
        ScenarioDetail reordered = (await processes.ListScenariosAsync(s_workspace, domain, cancellationToken)).Single(item => item.Id == second.Id);
        _ = await Change(SetScenarioFlowRequest.TypeName,
            () => processes.SetScenarioFlowAsync(new(s_workspace, domain, second.Id, s_billingFlow, reordered.Version), cancellationToken),
            saved => Scenario(domain, saved.Id));
        ProcessFlowResult billing = await processes.ReadFlowAsync(s_workspace, domain, s_billingFlow, cancellationToken);
        _ = await Change(SaveFlowRequest.TypeName,
            () => processes.SaveFlowAsync(new(s_workspace, domain, s_billingFlow, "Send and file an invoice", null, null,
                billing.Flow.StructureVersion), cancellationToken),
            _ => Flow(domain, s_billingFlow));
        return changes;
    }
}
