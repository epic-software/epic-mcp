namespace Epic.Index.Domain;

/// <summary>
/// The citations that the statements of one composition make of one uploaded document.
/// </summary>
/// <param name="Document">The cited document.</param>
/// <param name="Citations">The citations, in the order of the statements. Never empty.</param>
public sealed record DocumentCitations(DocumentId Document, IReadOnlyList<StatementCitation> Citations);
