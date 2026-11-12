namespace Epic.Providers.Contracts.WorkItems;

/// <summary>
/// Carries complete Markdown and a source locator without exposing provider credentials.
/// </summary>
public sealed record WorkItemReportDto(int WorkItemId, string Title, string SourceUrl, string Markdown);
