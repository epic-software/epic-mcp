namespace Epic.Providers.Contracts.WorkItems;

/// <summary>
/// Reports an unavailable work item report without exposing provider credentials.
/// </summary>
public sealed class WorkItemReportAccessException(string message) : Exception(message);
