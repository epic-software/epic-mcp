namespace Epic.Contracts;

/// <summary>
/// Carries complete Markdown and a source locator without exposing provider credentials.
/// </summary>
public sealed record WorkItemReport(int WorkItemId, string Title, string SourceUrl, string Markdown);
