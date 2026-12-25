using Epic.Designer.Contracts;

namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// The paths of version 1 of the Designer API of a host. Every text ID is escaped as one path segment.
/// </summary>
internal static class DesignerHostPaths
{
    private const string Root = "/api/designer/v1";

    /// <summary>
    /// The path at which a host states the version of the contract it speaks.
    /// </summary>
    internal const string Contract = Root + "/contract";

    /// <summary>
    /// The path at which a host lists the workspaces it serves, when its contract states that it does.
    /// </summary>
    internal const string Catalog = Root + "/catalog";

    /// <summary>
    /// The path that takes typed requests.
    /// </summary>
    internal const string Requests = Root + "/requests";

    internal static string Domains(Guid workspaceId) => $"{Workspace(workspaceId)}/domains";

    internal static string Domain(Guid workspaceId, string domainId) => $"{Domains(workspaceId)}/{Segment(domainId)}";

    internal static string Scenarios(Guid workspaceId, string domainId) => $"{Domain(workspaceId, domainId)}/scenarios";

    internal static string ScenarioChoices(Guid workspaceId, string domainId) => $"{Domain(workspaceId, domainId)}/scenario-choices";

    internal static string Flows(Guid workspaceId, string domainId) => $"{Domain(workspaceId, domainId)}/flows";

    internal static string Flow(Guid workspaceId, string domainId, Guid flowId) => $"{Flows(workspaceId, domainId)}/{flowId:D}";

    internal static string Requirements(Guid workspaceId) => $"{Workspace(workspaceId)}/requirements";

    internal static string Sources(Guid workspaceId) => $"{Workspace(workspaceId)}/sources";

    internal static string Source(Guid workspaceId, Guid sourceId) => $"{Sources(workspaceId)}/{sourceId:D}";

    internal static string Update(Guid workspaceId, Guid updateId) => $"{Workspace(workspaceId)}/updates/{updateId:D}";

    internal static string History(Guid workspaceId, Guid stepId, string requirementId) =>
        $"{Workspace(workspaceId)}/steps/{stepId:D}/requirements/{Segment(requirementId)}/updates";

    internal static string ScenarioTrace(Guid workspaceId, string domainId, string scenarioId) => $"{Scenario(workspaceId, domainId, scenarioId)}/trace";

    internal static string ScenarioWorkItems(Guid workspaceId, string domainId, string scenarioId) =>
        $"{Scenario(workspaceId, domainId, scenarioId)}/work-items";

    internal static string RequirementTrace(Guid workspaceId, string requirementId) => $"{Requirements(workspaceId)}/{Segment(requirementId)}/trace";

    private static string Scenario(Guid workspaceId, string domainId, string scenarioId) =>
        $"{Scenarios(workspaceId, domainId)}/{Segment(scenarioId)}";

    private static string Workspace(Guid workspaceId) => $"{Root}/workspaces/{workspaceId:D}";

    // A value that cannot be one segment would turn the read into one of another resource. The service refuses an
    // empty ID the same way.
    private static string Segment(string? value) =>
        string.IsNullOrWhiteSpace(value) || value is "." or ".."
            ? throw new DesignerValidationException("The ID is required.")
            : Uri.EscapeDataString(value);
}
