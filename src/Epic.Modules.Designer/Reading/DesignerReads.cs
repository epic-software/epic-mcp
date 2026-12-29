using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Modules.Designer.Requests;

namespace Epic.Modules.Designer.Reading;

/// <summary>
/// Answers an address with the one service read it names, in the shape the earlier tool for the same data returns.
/// </summary>
/// <remarks>
/// <para>
/// A result is the JSON of what the service returned, as the earlier tool wrote it, with the address that was read
/// in front, after the notice for third-party text when there is one. Every item in it gets its own
/// <c>address</c> next to the version it already has, so a model never builds an address. A list adds <c>next</c>
/// when a page follows.
/// </para>
/// <para>
/// Every way an address can name nothing gets the one answer <see cref="NotFound"/>: a form no read answers, a
/// workspace that does not exist or that the caller may not read, and an item that is not there. The services
/// already answer a hidden workspace as one that does not exist; this class makes the words the same as well.
/// </para>
/// <para>
/// The requirement trace reads work items from their providers, and only an installation with the provider ports
/// has it. Without it, a requirement reads from the shared requirements, so its address still answers.
/// </para>
/// </remarks>
/// <param name="definitions">The context definitions.</param>
/// <param name="processes">The scenarios and process flows.</param>
/// <param name="requirements">The shared requirements.</param>
/// <param name="traces">The requirement trace, or <see langword="null"/> when the installation has no provider ports.</param>
/// <param name="contracts">The contracts of the request types of <c>designer_change</c> in this installation.</param>
/// <param name="sources">The recorded Git sources, or <see langword="null"/> when the storage does not keep what PCs record.</param>
/// <param name="evidence">The recorded assessments, or <see langword="null"/> when the storage does not keep what PCs record.</param>
internal sealed class DesignerReads(IDesignerDefinitions definitions, IDesignerProcesses processes, IDesignerRequirements requirements,
    IDesignerTraces? traces, DesignerChangeContracts contracts, IDesignerSourceRecords? sources = null, IDesignerEvidenceRecords? evidence = null)
{
    /// <summary>
    /// The one answer for an address that names nothing the caller can read.
    /// </summary>
    internal const string NotFound =
        "Designer has nothing at that address. Take addresses from the results of designer_catalog and of earlier designer_read calls; do not build one.";

    private const string NoPages = "Only a list is read in pages. Pass a cursor only with the address of a list.";
    private const string AddressMember = "address";
    private const string NextMember = "next";
    private const string NoticeMember = "dataNotice";

    /// <summary>
    /// Reads the catalogue of a workspace.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The address of the workspace, its domains with their addresses and the address of its requirements.</returns>
    /// <exception cref="DesignerNotFoundException">The caller cannot read the workspace, or it does not exist.</exception>
    internal Task<DesignerCatalogResult> CatalogAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        FoundAsync(() => ReadCatalogAsync(workspaceId, cancellationToken));

    /// <summary>
    /// Reads what an address names.
    /// </summary>
    /// <param name="address">The address the caller gave.</param>
    /// <param name="cursor">The cursor of the page to read, or <see langword="null"/> for the first page or an item.</param>
    /// <param name="limit">The most items a page holds.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The result as JSON.</returns>
    /// <exception cref="DesignerNotFoundException">The address names nothing the caller can read.</exception>
    /// <exception cref="DesignerValidationException">The cursor is not one a page returned, or the address names an item.</exception>
    internal async Task<JsonObject> ReadAsync(string? address, string? cursor, int limit, CancellationToken cancellationToken)
    {
        if (address is null || DesignerReadAddress.Read(address) is not { } target)
        {
            throw new DesignerNotFoundException(NotFound);
        }

        if (cursor is not null && !target.IsList)
        {
            throw new DesignerValidationException(NoPages);
        }

        var page = DesignerPage.Read(cursor, limit);
        return await FoundAsync(() => ReadAsync(address, target, page, cancellationToken)).ConfigureAwait(false);
    }

    private async Task<JsonObject> ReadAsync(string address, DesignerReadTarget target, DesignerPage page, CancellationToken cancellationToken)
    {
        Guid workspace = target.WorkspaceId;
        return target switch
        {
            DesignerReadTarget.Workspace => Json(await ReadCatalogAsync(workspace, cancellationToken).ConfigureAwait(false)),
            DesignerReadTarget.Domains => Page(address, "domains", page,
                await definitions.ListDomainsAsync(workspace, cancellationToken).ConfigureAwait(false),
                domain => Item(domain, DesignerAddress.OfDomain(workspace, domain.Id))),
            DesignerReadTarget.Domain read => await DomainAsync(address, read, cancellationToken).ConfigureAwait(false),
            DesignerReadTarget.Concept read => One(address, "concept", (await definitions.ReadDomainAsync(workspace, read.DomainId, cancellationToken)
                    .ConfigureAwait(false)).Concepts.SingleOrDefault(concept => string.Equals(concept.Id, read.ConceptId, StringComparison.Ordinal)),
                concept => DesignerAddress.OfConcept(workspace, concept.DomainId, concept.Id)),
            DesignerReadTarget.Field read => One(address, "field", (await definitions.ReadDomainAsync(workspace, read.DomainId, cancellationToken)
                    .ConfigureAwait(false)).Fields.SingleOrDefault(field => string.Equals(field.ConceptId, read.ConceptId, StringComparison.Ordinal)
                    && string.Equals(field.Id, read.FieldId, StringComparison.Ordinal)),
                field => DesignerAddress.OfField(workspace, field.DomainId, field.ConceptId, field.Id)),
            DesignerReadTarget.Relationship read => One(address, "relationship", (await definitions.ReadDomainAsync(workspace, read.DomainId, cancellationToken)
                    .ConfigureAwait(false)).Relationships.SingleOrDefault(relationship => string.Equals(relationship.SourceId, read.SourceId, StringComparison.Ordinal)
                    && string.Equals(relationship.Role, read.Role, StringComparison.Ordinal)),
                relationship => DesignerAddress.OfRelationship(workspace, relationship.DomainId, relationship.SourceId, relationship.Role)),
            DesignerReadTarget.Scenarios read => Page(address, "scenarios", page,
                await processes.ListScenariosAsync(workspace, read.DomainId, cancellationToken).ConfigureAwait(false), ScenarioItem),
            DesignerReadTarget.Scenario read => Addressed(new JsonObject
            {
                ["scenario"] = ScenarioItem((await processes.ListScenariosAsync(workspace, read.DomainId, cancellationToken).ConfigureAwait(false))
                    .SingleOrDefault(scenario => string.Equals(scenario.Id, read.ScenarioId, StringComparison.Ordinal)) ?? throw new DesignerNotFoundException(NotFound))
            }, address),
            DesignerReadTarget.Flows read => Page(address, "flows", page,
                await processes.ListFlowsAsync(workspace, read.DomainId, cancellationToken).ConfigureAwait(false),
                flow => Item(flow, DesignerAddress.OfFlow(workspace, read.DomainId, flow.Id))),
            DesignerReadTarget.Flow read => await FlowAsync(address, read, cancellationToken).ConfigureAwait(false),
            DesignerReadTarget.Step read => One(address, "step", (await processes.ReadFlowAsync(workspace, read.DomainId, read.FlowId, cancellationToken)
                    .ConfigureAwait(false)).Steps.SingleOrDefault(step => step.Id == read.StepId),
                step => DesignerAddress.OfStep(workspace, read.DomainId, step.ProcessFlowId, step.Id)),
            DesignerReadTarget.Requirements => Page(address, "requirements", page,
                await requirements.ListRequirementsAsync(workspace, cancellationToken).ConfigureAwait(false),
                requirement => Item(requirement, DesignerAddress.OfRequirement(workspace, requirement.Id))),
            DesignerReadTarget.Requirement read => await RequirementAsync(address, read, cancellationToken).ConfigureAwait(false),
            DesignerReadTarget.Source read when sources is not null => One(address, "source",
                (await sources.ReadAsync(workspace, read.SourceId, null, cancellationToken).ConfigureAwait(false)).Source,
                source => DesignerAddress.OfSource(workspace, source.Id)),
            DesignerReadTarget.Update read when evidence is not null => Addressed(Json(ImplementationUpdateResult.From(
                await evidence.ReadUpdateAsync(workspace, read.UpdateId, cancellationToken).ConfigureAwait(false))), address),
            DesignerReadTarget.Contract read => contracts.Read(read.Address) ?? throw new DesignerNotFoundException(NotFound),
            _ => throw new DesignerNotFoundException(NotFound)
        };
    }

    private async Task<DesignerCatalogResult> ReadCatalogAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        DomainDetail[] domains = await definitions.ListDomainsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return new(DesignerAddress.OfWorkspace(workspaceId),
            [.. domains.Select(domain => new DesignerCatalogDomain(domain.Id, domain.Name, domain.Version, DesignerAddress.OfDomain(workspaceId, domain.Id),
                DesignerReadAddress.OfScenarios(workspaceId, domain.Id), DesignerReadAddress.OfFlows(workspaceId, domain.Id)))],
            DesignerReadAddress.OfDomains(workspaceId), DesignerReadAddress.OfRequirements(workspaceId));
    }

    // The domain with its concepts, fields and relationships, as designer_domain_read returns it.
    private async Task<JsonObject> DomainAsync(string address, DesignerReadTarget.Domain read, CancellationToken cancellationToken)
    {
        Guid workspace = read.WorkspaceId;
        DomainModel model = await definitions.ReadDomainAsync(workspace, read.DomainId, cancellationToken).ConfigureAwait(false);
        JsonObject result = Json(model);
        result["domain"]![AddressMember] = DesignerAddress.OfDomain(workspace, model.Domain.Id);
        AddressEach(result["concepts"], model.Concepts, concept => DesignerAddress.OfConcept(workspace, concept.DomainId, concept.Id));
        AddressEach(result["fields"], model.Fields, field => DesignerAddress.OfField(workspace, field.DomainId, field.ConceptId, field.Id));
        AddressEach(result["relationships"], model.Relationships,
            relationship => DesignerAddress.OfRelationship(workspace, relationship.DomainId, relationship.SourceId, relationship.Role));
        return Addressed(result, address);
    }

    // The flow with its steps, as designer_flow_read returns it. A step is part of its flow, and its address is below the
    // address of the flow.
    private async Task<JsonObject> FlowAsync(string address, DesignerReadTarget.Flow read, CancellationToken cancellationToken)
    {
        ProcessFlowResult flow = await processes.ReadFlowAsync(read.WorkspaceId, read.DomainId, read.FlowId, cancellationToken).ConfigureAwait(false);
        JsonObject result = Json(flow);
        result["flow"]![AddressMember] = DesignerAddress.OfFlow(read.WorkspaceId, read.DomainId, flow.Flow.Id);
        AddressEach(result["steps"], flow.Steps, step => DesignerAddress.OfStep(read.WorkspaceId, read.DomainId, step.ProcessFlowId, step.Id));
        return Addressed(result, address);
    }

    // The requirement as designer_requirement_read returns it, with the notice for the work item titles in front.
    private async Task<JsonObject> RequirementAsync(string address, DesignerReadTarget.Requirement read, CancellationToken cancellationToken)
    {
        if (traces is null)
        {
            string id = NormalizeRequirementId(read.RequirementId);
            RequirementDetail[] all = await requirements.ListRequirementsAsync(read.WorkspaceId, cancellationToken).ConfigureAwait(false);
            return One(address, "requirement", all.SingleOrDefault(requirement => string.Equals(requirement.Id, id, StringComparison.Ordinal)),
                requirement => DesignerAddress.OfRequirement(read.WorkspaceId, requirement.Id));
        }

        RequirementTrace trace = await traces.ReadRequirementAsync(read.WorkspaceId, read.RequirementId, cancellationToken).ConfigureAwait(false);
        JsonObject result = Json(RequirementTraceResult.From(trace));
        result["requirement"]![AddressMember] = DesignerAddress.OfRequirement(read.WorkspaceId, trace.Requirement.Id);
        return Addressed(result, address);
    }

    // An ID that the domain refuses, such as one that is too long, names no requirement.
    private static string NormalizeRequirementId(string requirementId)
    {
        try
        {
            return Epic.Designer.Domain.Requirement.NormalizeId(requirementId);
        }
        catch (Epic.Designer.Domain.DefinitionRuleException)
        {
            throw new DesignerNotFoundException(NotFound);
        }
    }

    private static JsonObject ScenarioItem(ScenarioDetail scenario)
    {
        JsonObject item = Item(scenario, DesignerAddress.OfScenario(scenario.WorkspaceId, scenario.DomainId, scenario.Id));
        item["flowAddress"] = scenario.ProcessFlowId is { } flowId ? DesignerAddress.OfFlow(scenario.WorkspaceId, scenario.DomainId, flowId) : null;
        return item;
    }

    private static JsonObject One<T>(string address, string member, T? value, Func<T, string> addressOf) where T : class =>
        value is null ? throw new DesignerNotFoundException(NotFound) : Addressed(new JsonObject { [member] = Item(value, addressOf(value)) }, address);

    private static JsonObject Page<T>(string address, string member, DesignerPage page, IReadOnlyList<T> all, Func<T, JsonObject> item)
    {
        (T[] items, string? next) = page.Take(all);
        var result = new JsonObject { [AddressMember] = address, [member] = new JsonArray([.. items.Select(value => (JsonNode)item(value))]) };
        if (next is not null)
        {
            result[NextMember] = next;
        }

        return result;
    }

    private static JsonObject Item<T>(T value, string address)
    {
        JsonObject item = Json(value);
        item[AddressMember] = address;
        return item;
    }

    private static void AddressEach<T>(JsonNode? list, IReadOnlyList<T> values, Func<T, string> addressOf)
    {
        JsonArray items = list?.AsArray() ?? throw new InvalidOperationException("A Designer list must be written as a JSON array.");
        for (int index = 0; index < values.Count; index++)
        {
            items[index]![AddressMember] = addressOf(values[index]);
        }
    }

    // The address leads the result. Only the notice for third-party text comes before it, because a reader must meet the
    // notice first.
    private static JsonObject Addressed(JsonObject result, string address)
    {
        result.Insert(result.ContainsKey(NoticeMember) ? 1 : 0, AddressMember, address);
        return result;
    }

    private static JsonObject Json<T>(T value) =>
        JsonSerializer.SerializeToNode(value, ModuleContract.Json)?.AsObject() ?? throw new InvalidOperationException("A Designer result must be written as a JSON object.");

    private static async Task<T> FoundAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception error) when (error is DesignerNotFoundException or DesignerValidationException)
        {
            // The IDs come from the address, so an ID the service refuses names nothing, as an absent one does.
            throw new DesignerNotFoundException(NotFound);
        }
    }
}
