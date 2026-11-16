namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Retains one claim revision and its serialized captured source passages.
/// </summary>
internal sealed record DossierStatementRevisionRow(string DossierId, string StatementRevisionId, string StatementId, string Markdown,
    string Sources, DateTimeOffset CreatedAtUtc);
