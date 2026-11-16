namespace Epic.Workspace.Contracts.WorkItems;

/// <summary>
/// Carries source evidence and its authoring format independently of any storage destination.
/// </summary>
public sealed record WorkItemReportDto(int WorkItemId, string Title, string SourceUrl, string Markdown,
    string DossierTemplate, string Instructions);
