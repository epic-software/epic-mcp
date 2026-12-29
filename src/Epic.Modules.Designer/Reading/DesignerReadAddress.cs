using Epic.Designer.Addresses;
using Epic.Requests;

namespace Epic.Modules.Designer.Reading;

/// <summary>
/// Writes the addresses that only a read knows, and maps every address <c>designer_read</c> takes to one read.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="DesignerAddress"/> writes and reads the addresses of items, one requirement among them. A read also
/// knows the lists: <c>epic://designer/{workspaceId}/domains</c>, <c>…/domains/{domainId}/scenarios</c>,
/// <c>…/domains/{domainId}/flows</c> and <c>…/requirements</c>. A list
/// address is the address of its owner with one more part, so its owner is read by <see cref="DesignerAddress"/>
/// and the rules of form stay in one place. A contract address (<see cref="ContractAddress"/>) maps to the contracts
/// read, which decides whether the installation offers what it names.
/// </para>
/// <para>
/// The reader is strict and total. An address of any other form, in any other spelling, maps to nothing. It checks
/// the form only: whether the workspace and the item exist is known to the read.
/// </para>
/// </remarks>
internal static class DesignerReadAddress
{
    private const string DomainList = "/domains";
    private const string ScenarioList = "/scenarios";
    private const string FlowList = "/flows";
    private const string RequirementList = "/requirements";

    /// <summary>
    /// Gets the address of the domains of a workspace.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <returns>The address.</returns>
    internal static string OfDomains(Guid workspaceId) => DesignerAddress.OfWorkspace(workspaceId) + DomainList;

    /// <summary>
    /// Gets the address of the scenarios of a domain.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="domainId">ID of the domain.</param>
    /// <returns>The address.</returns>
    internal static string OfScenarios(Guid workspaceId, string domainId) => DesignerAddress.OfDomain(workspaceId, domainId) + ScenarioList;

    /// <summary>
    /// Gets the address of the process flows of a domain.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="domainId">ID of the domain.</param>
    /// <returns>The address.</returns>
    internal static string OfFlows(Guid workspaceId, string domainId) => DesignerAddress.OfDomain(workspaceId, domainId) + FlowList;

    /// <summary>
    /// Gets the address of the shared requirements of a workspace.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <returns>The address.</returns>
    internal static string OfRequirements(Guid workspaceId) => DesignerAddress.OfWorkspace(workspaceId) + RequirementList;

    /// <summary>
    /// Maps an address to the one read that answers it.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>What the address names, or <see langword="null"/> when it has no form that a read answers.</returns>
    internal static DesignerReadTarget? Read(string? address)
    {
        if (address is null)
        {
            return null;
        }

        return ContractAddress.IsContractAddress(address) ? new DesignerReadTarget.Contract(address)
            : DesignerAddress.ReadWorkspace(address) is { } workspace ? new DesignerReadTarget.Workspace(workspace.WorkspaceId)
            : DesignerAddress.ReadDomain(address) is { } domain ? new DesignerReadTarget.Domain(domain.WorkspaceId, domain.DomainId)
            : DesignerAddress.ReadConcept(address) is { } concept ? new DesignerReadTarget.Concept(concept.WorkspaceId, concept.DomainId, concept.ConceptId)
            : DesignerAddress.ReadField(address) is { } field
                ? new DesignerReadTarget.Field(field.WorkspaceId, field.DomainId, field.ConceptId, field.FieldId)
            : DesignerAddress.ReadRelationship(address) is { } relationship
                ? new DesignerReadTarget.Relationship(relationship.WorkspaceId, relationship.DomainId, relationship.SourceId, relationship.Role)
            : DesignerAddress.ReadScenario(address) is { } scenario
                ? new DesignerReadTarget.Scenario(scenario.WorkspaceId, scenario.DomainId, scenario.ScenarioId)
            : DesignerAddress.ReadFlow(address) is { } flow ? new DesignerReadTarget.Flow(flow.WorkspaceId, flow.DomainId, flow.FlowId)
            : DesignerAddress.ReadStep(address) is { } step ? new DesignerReadTarget.Step(step.WorkspaceId, step.DomainId, step.FlowId, step.StepId)
            : DesignerAddress.ReadRequirement(address) is { } requirement
                ? new DesignerReadTarget.Requirement(requirement.WorkspaceId, requirement.RequirementId)
            : DesignerAddress.ReadSource(address) is { } source ? new DesignerReadTarget.Source(source.WorkspaceId, source.SourceId)
            : DesignerAddress.ReadUpdate(address) is { } update ? new DesignerReadTarget.Update(update.WorkspaceId, update.UpdateId)
            : ReadList(address);
    }

    // A list address is its owner's address with one more part.
    private static DesignerReadTarget? ReadList(string address) =>
        Owner(address, DomainList) is { } domains && DesignerAddress.ReadWorkspace(domains) is { } workspace
            ? new DesignerReadTarget.Domains(workspace.WorkspaceId)
        : Owner(address, RequirementList) is { } requirements && DesignerAddress.ReadWorkspace(requirements) is { } owner
            ? new DesignerReadTarget.Requirements(owner.WorkspaceId)
        : Owner(address, ScenarioList) is { } scenarios && DesignerAddress.ReadDomain(scenarios) is { } domain
            ? new DesignerReadTarget.Scenarios(domain.WorkspaceId, domain.DomainId)
        : Owner(address, FlowList) is { } flows && DesignerAddress.ReadDomain(flows) is { } flowDomain
            ? new DesignerReadTarget.Flows(flowDomain.WorkspaceId, flowDomain.DomainId)
        : null;

    private static string? Owner(string address, string list) =>
        address.EndsWith(list, StringComparison.Ordinal) ? address[..^list.Length] : null;
}
