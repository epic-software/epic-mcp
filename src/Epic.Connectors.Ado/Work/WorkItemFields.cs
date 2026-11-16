namespace Epic.Connectors.Ado.Work;

/// <summary>
/// The reference names of the work item fields the connector reads by name.
/// </summary>
internal static class WorkItemFields
{
    internal const string Id = "System.Id";
    internal const string Type = "System.WorkItemType";
    internal const string Title = "System.Title";
    internal const string State = "System.State";
    internal const string AssignedTo = "System.AssignedTo";
    internal const string Project = "System.TeamProject";

    /// <summary>
    /// The field that holds the steps of a test case, or of shared steps, as XML.
    /// </summary>
    internal const string Steps = "Microsoft.VSTS.TCM.Steps";
}
