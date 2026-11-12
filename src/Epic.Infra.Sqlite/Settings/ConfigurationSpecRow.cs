namespace Epic.Infra.Sqlite;

/// <summary>
/// Retains owner specifications independently of whether an owner has saved any values.
/// </summary>
internal sealed class ConfigurationSpecRow
{
    public required string OwnerId { get; set; }
    public required string Json { get; set; }
}
