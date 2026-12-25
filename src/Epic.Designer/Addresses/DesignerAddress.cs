namespace Epic.Designer.Addresses;

/// <summary>
/// Writes and reads the addresses of what Designer holds.
/// </summary>
/// <remarks>
/// <para>
/// An address names one thing without relying on a selected workspace or domain:
/// <c>epic://designer/{workspaceId}</c> is a workspace, <c>…/domains/{domainId}</c> a domain,
/// <c>…/domains/{domainId}/concepts/{conceptId}</c> a concept, <c>…/concepts/{conceptId}/fields/{fieldId}</c> a field,
/// <c>…/domains/{domainId}/relationships/{sourceId}/{role}</c> the relationship at a role of its source concept,
/// <c>…/domains/{domainId}/scenarios/{scenarioId}</c> a scenario, <c>…/domains/{domainId}/flows/{flowId}</c> a flow,
/// <c>…/flows/{flowId}/steps/{stepId}</c> a step of that flow and
/// <c>epic://designer/{workspaceId}/requirements/{requirementId}</c> a shared requirement of the workspace,
/// <c>epic://designer/{workspaceId}/sources/{sourceId}</c> a registered Git source and
/// <c>epic://designer/{workspaceId}/updates/{updateId}</c> a recorded implementation update.
/// </para>
/// <para>
/// Each address has one form. The workspace, a flow, a step, a source and an update are GUIDs in the form <c>D</c> with lower-case digits. Every
/// other ID is text, which <see cref="Uri.EscapeDataString(string)"/> writes, so an ID with a slash or a space keeps
/// its place. Reading refuses every other spelling: another case, an empty part, an escape that is not the one this
/// class writes, and an ID with white space at either end, which the domain would trim to another ID.
/// </para>
/// <para>
/// Reading checks the form only. Whether the thing exists is known to the store, inside the operation that uses it.
/// </para>
/// </remarks>
public static class DesignerAddress
{
    /// <summary>
    /// What every address of Designer starts with.
    /// </summary>
    public const string Prefix = "epic://designer/";

    private const string Domains = "domains";
    private const string Concepts = "concepts";
    private const string Fields = "fields";
    private const string Relationships = "relationships";
    private const string Scenarios = "scenarios";
    private const string Flows = "flows";
    private const string Requirements = "requirements";
    private const string Steps = "steps";
    private const string Sources = "sources";
    private const string Updates = "updates";

    /// <summary>
    /// Gets the address of a workspace.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <returns>The address.</returns>
    public static string OfWorkspace(Guid workspaceId) => Prefix + workspaceId.ToString("D");

    /// <summary>
    /// Gets the address of a domain.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the domain.</param>
    /// <param name="domainId">ID of the domain.</param>
    /// <returns>The address.</returns>
    public static string OfDomain(Guid workspaceId, string domainId) => $"{OfWorkspace(workspaceId)}/{Domains}/{Escape(domainId)}";

    /// <summary>
    /// Gets the address of a concept.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the domain.</param>
    /// <param name="domainId">ID of the domain that owns the concept.</param>
    /// <param name="conceptId">ID of the concept.</param>
    /// <returns>The address.</returns>
    public static string OfConcept(Guid workspaceId, string domainId, string conceptId) =>
        $"{OfDomain(workspaceId, domainId)}/{Concepts}/{Escape(conceptId)}";

    /// <summary>
    /// Gets the address of a field.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the domain.</param>
    /// <param name="domainId">ID of the domain that owns the concept.</param>
    /// <param name="conceptId">ID of the concept that owns the field.</param>
    /// <param name="fieldId">ID of the field.</param>
    /// <returns>The address.</returns>
    public static string OfField(Guid workspaceId, string domainId, string conceptId, string fieldId) =>
        $"{OfConcept(workspaceId, domainId, conceptId)}/{Fields}/{Escape(fieldId)}";

    /// <summary>
    /// Gets the address of the relationship at a role of its source concept.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the domain.</param>
    /// <param name="domainId">ID of the domain that owns both concepts.</param>
    /// <param name="sourceId">ID of the concept that holds the role.</param>
    /// <param name="role">The role, as the domain keeps it: trimmed.</param>
    /// <returns>The address.</returns>
    public static string OfRelationship(Guid workspaceId, string domainId, string sourceId, string role) =>
        $"{OfDomain(workspaceId, domainId)}/{Relationships}/{Escape(sourceId)}/{Escape(role)}";

    /// <summary>
    /// Gets the address of a scenario.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the domain.</param>
    /// <param name="domainId">ID of the domain that owns the scenario.</param>
    /// <param name="scenarioId">ID of the scenario, as the domain keeps it: trimmed.</param>
    /// <returns>The address.</returns>
    public static string OfScenario(Guid workspaceId, string domainId, string scenarioId) =>
        $"{OfDomain(workspaceId, domainId)}/{Scenarios}/{Escape(scenarioId)}";

    /// <summary>
    /// Gets the address of a process flow.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the domain.</param>
    /// <param name="domainId">ID of the domain that owns the flow.</param>
    /// <param name="flowId">ID of the flow.</param>
    /// <returns>The address.</returns>
    public static string OfFlow(Guid workspaceId, string domainId, Guid flowId) =>
        $"{OfDomain(workspaceId, domainId)}/{Flows}/{flowId:D}";

    /// <summary>
    /// Gets the address of a step of a process flow.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the domain.</param>
    /// <param name="domainId">ID of the domain that owns the flow.</param>
    /// <param name="flowId">ID of the flow that owns the step.</param>
    /// <param name="stepId">ID of the step.</param>
    /// <returns>The address.</returns>
    public static string OfStep(Guid workspaceId, string domainId, Guid flowId, Guid stepId) =>
        $"{OfFlow(workspaceId, domainId, flowId)}/{Steps}/{stepId:D}";

    /// <summary>
    /// Gets the address of a shared requirement.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the requirement.</param>
    /// <param name="requirementId">ID of the requirement, such as REQ-01.</param>
    /// <returns>The address.</returns>
    public static string OfRequirement(Guid workspaceId, string requirementId) =>
        $"{OfWorkspace(workspaceId)}/{Requirements}/{Escape(requirementId)}";

    /// <summary>
    /// Gets the address of a registered Git source.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the source.</param>
    /// <param name="sourceId">ID of the source.</param>
    /// <returns>The address.</returns>
    public static string OfSource(Guid workspaceId, Guid sourceId) => $"{OfWorkspace(workspaceId)}/{Sources}/{sourceId:D}";

    /// <summary>
    /// Gets the address of a recorded implementation update.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the update.</param>
    /// <param name="updateId">ID of the update.</param>
    /// <returns>The address.</returns>
    public static string OfUpdate(Guid workspaceId, Guid updateId) => $"{OfWorkspace(workspaceId)}/{Updates}/{updateId:D}";

    /// <summary>
    /// Reads the address of a workspace.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The workspace, or <see langword="null"/> when the address does not have exactly that form.</returns>
    public static DesignerWorkspaceTarget? ReadWorkspace(string? address) =>
        Segments(address) is [var workspace] && ReadGuid(workspace) is { } workspaceId ? new(workspaceId) : null;

    /// <summary>
    /// Reads the address of a domain.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The domain, or <see langword="null"/> when the address does not have exactly that form.</returns>
    public static DesignerDomainTarget? ReadDomain(string? address) =>
        Segments(address) is [var workspace, Domains, var domain] && ReadGuid(workspace) is { } workspaceId && ReadKey(domain) is { } domainId
            ? new(workspaceId, domainId)
            : null;

    /// <summary>
    /// Reads the address of a concept.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The concept, or <see langword="null"/> when the address does not have exactly that form.</returns>
    public static DesignerConceptTarget? ReadConcept(string? address) =>
        Segments(address) is [var workspace, Domains, var domain, Concepts, var concept] && ReadGuid(workspace) is { } workspaceId
            && ReadKey(domain) is { } domainId && ReadKey(concept) is { } conceptId
            ? new(workspaceId, domainId, conceptId)
            : null;

    /// <summary>
    /// Reads the address of a field.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The field, or <see langword="null"/> when the address does not have exactly that form.</returns>
    public static DesignerFieldTarget? ReadField(string? address) =>
        Segments(address) is [var workspace, Domains, var domain, Concepts, var concept, Fields, var field] && ReadGuid(workspace) is { } workspaceId
            && ReadKey(domain) is { } domainId && ReadKey(concept) is { } conceptId && ReadKey(field) is { } fieldId
            ? new(workspaceId, domainId, conceptId, fieldId)
            : null;

    /// <summary>
    /// Reads the address of the relationship at a role of its source concept.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The relationship, or <see langword="null"/> when the address does not have exactly that form.</returns>
    public static DesignerRelationshipTarget? ReadRelationship(string? address) =>
        Segments(address) is [var workspace, Domains, var domain, Relationships, var source, var role] && ReadGuid(workspace) is { } workspaceId
            && ReadKey(domain) is { } domainId && ReadKey(source) is { } sourceId && ReadKey(role) is { } roleName
            ? new(workspaceId, domainId, sourceId, roleName)
            : null;

    /// <summary>
    /// Reads the address of a scenario.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The scenario, or <see langword="null"/> when the address does not have exactly that form.</returns>
    public static DesignerScenarioTarget? ReadScenario(string? address) =>
        Segments(address) is [var workspace, Domains, var domain, Scenarios, var scenario] && ReadGuid(workspace) is { } workspaceId
            && ReadKey(domain) is { } domainId && ReadKey(scenario) is { } scenarioId
            ? new(workspaceId, domainId, scenarioId)
            : null;

    /// <summary>
    /// Reads the address of a process flow.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The flow, or <see langword="null"/> when the address does not have exactly that form.</returns>
    public static DesignerFlowTarget? ReadFlow(string? address) =>
        Segments(address) is [var workspace, Domains, var domain, Flows, var flow] && ReadGuid(workspace) is { } workspaceId
            && ReadKey(domain) is { } domainId && ReadGuid(flow) is { } flowId
            ? new(workspaceId, domainId, flowId)
            : null;

    /// <summary>
    /// Reads the address of a step of a process flow.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The step, or <see langword="null"/> when the address does not have exactly that form.</returns>
    public static DesignerStepTarget? ReadStep(string? address) =>
        Segments(address) is [var workspace, Domains, var domain, Flows, var flow, Steps, var step] && ReadGuid(workspace) is { } workspaceId
            && ReadKey(domain) is { } domainId && ReadGuid(flow) is { } flowId && ReadGuid(step) is { } stepId
            ? new(workspaceId, domainId, flowId, stepId)
            : null;

    /// <summary>
    /// Reads the address of a shared requirement.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The requirement, or <see langword="null"/> when the address does not have exactly that form.</returns>
    public static DesignerRequirementTarget? ReadRequirement(string? address) =>
        Segments(address) is [var workspace, Requirements, var requirement] && ReadGuid(workspace) is { } workspaceId
            && ReadKey(requirement) is { } requirementId
            ? new(workspaceId, requirementId)
            : null;

    /// <summary>
    /// Reads the address of a registered Git source.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The source, or <see langword="null"/> when the address does not have exactly that form.</returns>
    public static DesignerSourceTarget? ReadSource(string? address) =>
        Segments(address) is [var workspace, Sources, var source] && ReadGuid(workspace) is { } workspaceId && ReadGuid(source) is { } sourceId
            ? new(workspaceId, sourceId)
            : null;

    /// <summary>
    /// Reads the address of a recorded implementation update.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The update, or <see langword="null"/> when the address does not have exactly that form.</returns>
    public static DesignerUpdateTarget? ReadUpdate(string? address) =>
        Segments(address) is [var workspace, Updates, var update] && ReadGuid(workspace) is { } workspaceId && ReadGuid(update) is { } updateId
            ? new(workspaceId, updateId)
            : null;

    // Writes a text ID as one part of an address. An ID that reading would refuse is a programming error.
    private static string Escape(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.Length == 0 || char.IsWhiteSpace(id[0]) || char.IsWhiteSpace(id[^1])
            ? throw new ArgumentOutOfRangeException(nameof(id), "An ID in an address is not empty and has no white space at either end.")
            : Uri.EscapeDataString(id);
    }

    // The parts after the prefix, or nothing when the text is no address of Designer or has an empty part.
    private static string[]? Segments(string? address)
    {
        if (address is null || !address.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        string[] segments = address[Prefix.Length..].Split('/');
        return Array.Exists(segments, segment => segment.Length == 0) ? null : segments;
    }

    // A GUID in its one form: D, lower-case digits, not empty.
    private static Guid? ReadGuid(string text) =>
        Guid.TryParseExact(text, "D", out Guid id) && id != Guid.Empty && string.Equals(id.ToString("D"), text, StringComparison.Ordinal)
            ? id
            : null;

    // A text ID in its one form: what Escape writes for an ID that is not blank and has no white space at either end.
    private static string? ReadKey(string text)
    {
        string id = Uri.UnescapeDataString(text);
        return id.Length > 0 && !char.IsWhiteSpace(id[0]) && !char.IsWhiteSpace(id[^1])
            && string.Equals(Uri.EscapeDataString(id), text, StringComparison.Ordinal)
            ? id
            : null;
    }
}
