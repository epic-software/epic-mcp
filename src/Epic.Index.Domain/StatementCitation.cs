namespace Epic.Index.Domain;

/// <summary>
/// One source of a statement, with the statement it belongs to.
/// </summary>
/// <param name="StatementId">The statement that cites the source.</param>
/// <param name="Source">The source, with the passage it quotes.</param>
public sealed record StatementCitation(Guid StatementId, SourceReference Source);
