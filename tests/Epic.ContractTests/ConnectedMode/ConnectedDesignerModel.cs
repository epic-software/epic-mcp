using System.Text.Json;
using Epic.Designer.Contracts;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Arranges a Designer model on the host through its local services, reads it through any set of the services, and
/// makes a series of changes through the remote services.
/// </summary>
/// <param name="DomainId">The domain of the model.</param>
/// <param name="ControlFlowId">A root flow without a scenario.</param>
/// <param name="Scenario">The receipt of the scenario that the model was created with.</param>
internal sealed record ConnectedDesignerModel(string DomainId, Guid ControlFlowId, ScenarioCreationReceipt Scenario)
{
    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;
    private static readonly Guid s_controlFlow = new("71000000-0000-0000-0000-000000000001");
    private static readonly Guid s_controlStep = new("71000000-0000-0000-0000-000000000002");
    private static readonly Guid s_creationKey = new("71000000-0000-0000-0000-000000000003");

    /// <summary>
    /// Arranges a domain with two concepts, a field, a relationship, a root flow with a step and a linked requirement,
    /// and a scenario with a root flow, a subprocess, steps and a requirement link.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <param name="cancellationToken">Ends the arrangement.</param>
    /// <returns>The model.</returns>
    internal static async Task<ConnectedDesignerModel> ArrangeAsync(ConnectedDesignerHost host, CancellationToken cancellationToken)
    {
        IDesignerDefinitions definitions = host.Local<IDesignerDefinitions>();
        IDesignerProcesses processes = host.Local<IDesignerProcesses>();
        string domain = (await definitions.SaveDomainAsync(s_workspace, null,
            new("Ordering", "Takes customer orders.", "Orders", null, null, "Draft"), cancellationToken)).Id;
        ConceptDetail order = await definitions.SaveConceptAsync(s_workspace, domain, null,
            new("Order", "A customer's request to buy.", "AggregateRoot", null, "Draft"), cancellationToken);
        ConceptDetail customer = await definitions.SaveConceptAsync(s_workspace, domain, null,
            new("Customer", "Somebody who buys.", "AggregateRoot", null, "Draft"), cancellationToken);
        _ = await definitions.SaveFieldAsync(s_workspace, domain, order.Id, null, new("Total", "Money", true, null), cancellationToken);
        _ = await definitions.SaveRelationshipAsync(s_workspace, domain, order.Id, "customer", customer.Id, "References", null, cancellationToken);
        _ = await processes.SaveFlowAsync(new(s_workspace, domain, s_controlFlow, "Retained control", null, null,
            Steps: [new(s_controlStep, "Check", "Retain the quoted price", 0)]), cancellationToken);
        StepRequirementLinkReceipt seeded = await host.Local<IDesignerRequirements>()
            .LinkRequirementAsync(new(s_workspace, s_controlStep, "REQ-PRICE", "Retain the quoted price."), cancellationToken);
        ScenarioCreationReceipt scenario = await host.Local<IDesignerScenarioCreation>()
            .CreateAsync(Plan(domain, "quote-request", "REQ-PRICE", seeded.Requirement.DescriptionVersion, 0), s_creationKey, cancellationToken);
        return new(domain, s_controlFlow, scenario);
    }

    /// <summary>
    /// Builds a plan of a scenario with a root flow, a subprocess, three steps and one requirement link.
    /// </summary>
    /// <param name="domainId">The domain.</param>
    /// <param name="id">The scenario ID.</param>
    /// <param name="requirementId">The requirement to link to the step that sets the price.</param>
    /// <param name="wordingVersion">The wording version of that requirement.</param>
    /// <param name="position">The position of the scenario in the section Sales.</param>
    /// <returns>The plan.</returns>
    internal static ScenarioCreationPlan Plan(string domainId, string id, string requirementId, string wordingVersion, int position) =>
        new(s_workspace, domainId, id, "Quote request " + id, Narrative(position, "Quotes"),
            new("root", "Quote request", [new("receive", "Receive", "Read the quote request", 0)],
            [
                new("discount", "pricing", "Discount review", 1, [new("discount-review", "Review discount", "Confirm the discount", 0)]),
                new("pricing", "root", "Pricing", 1, [new("quote", "Set price", "Retain the quoted price", 0)])
            ]),
            [new(requirementId.ToLowerInvariant(), "quote", wordingVersion)]);

    /// <summary>
    /// Builds a narrative in the section Sales.
    /// </summary>
    /// <param name="position">The position of the scenario in the section.</param>
    /// <param name="group">The group in the section, or <see langword="null"/> for none.</param>
    /// <returns>The narrative.</returns>
    internal static ScenarioNarrative Narrative(int position, string? group) => new("Give the customer a quote", new([], []),
        new("Sales", "The customer requests a quote", [], ["Receive request", "Set a price"]),
        ["The quote is available"], [], [], "", new("Sales", group, 0, position));

    /// <summary>
    /// Reads everything of the model through one set of services, each read as its JSON.
    /// </summary>
    /// <param name="definitions">The definitions.</param>
    /// <param name="processes">The processes.</param>
    /// <param name="requirements">The requirements.</param>
    /// <param name="creation">The creation of scenarios.</param>
    /// <param name="cancellationToken">Ends the reads.</param>
    /// <returns>The reads in a fixed order.</returns>
    internal async Task<string[]> ReadAsync(IDesignerDefinitions definitions, IDesignerProcesses processes, IDesignerRequirements requirements,
        IDesignerScenarioCreation creation, CancellationToken cancellationToken) =>
    [
        Json(await definitions.ListDomainsAsync(s_workspace, cancellationToken)),
        Json(await definitions.ReadDomainAsync(s_workspace, DomainId, cancellationToken)),
        Json(await processes.ListScenariosAsync(s_workspace, DomainId, cancellationToken)),
        Json(await processes.ListScenarioChoicesAsync(s_workspace, DomainId, cancellationToken)),
        Json(await processes.ListFlowsAsync(s_workspace, DomainId, cancellationToken)),
        Json(await processes.ReadFlowAsync(s_workspace, DomainId, ControlFlowId, cancellationToken)),
        .. await Task.WhenAll(Scenario.Flows.Select(async flow => Json(await processes.ReadFlowAsync(s_workspace, DomainId, flow.Id, cancellationToken)))),
        Json(await requirements.ListRequirementsAsync(s_workspace, cancellationToken)),
        Json(await creation.PreviewAsync(Plan(DomainId, "quote-preview", "REQ-PRICE",
            (await requirements.ListRequirementsAsync(s_workspace, cancellationToken)).Single().DescriptionVersion, 1), cancellationToken))
    ];

    /// <summary>
    /// Writes a record as JSON, so that records with arrays compare by their content.
    /// </summary>
    /// <param name="value">The record.</param>
    /// <returns>The JSON.</returns>
    internal static string Json(object value) => JsonSerializer.Serialize(value, value.GetType(), JsonSerializerOptions.Web);
}
