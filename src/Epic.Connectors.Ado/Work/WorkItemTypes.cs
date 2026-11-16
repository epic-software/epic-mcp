namespace Epic.Connectors.Ado.Work;

/// <summary>
/// The names of the work item types the connector treats in a special way.
/// </summary>
internal static class WorkItemTypes
{
    /// <summary>
    /// A work item whose steps are shown as a numbered list.
    /// </summary>
    internal const string TestCase = "Test Case";

    /// <summary>
    /// A work item that holds steps which test cases refer to.
    /// </summary>
    internal const string SharedSteps = "Shared Steps";
}
