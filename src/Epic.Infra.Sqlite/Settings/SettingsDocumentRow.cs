namespace Epic.Infra.Sqlite;

/// <summary>Stores the connector payload without importing its runtime model.</summary>
internal sealed class SettingsDocumentRow
{
    public required string OwnerId { get; set; }
    public required string Json { get; set; }
}
