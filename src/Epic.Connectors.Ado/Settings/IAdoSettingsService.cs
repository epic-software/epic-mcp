namespace Epic.Connectors.Ado.Settings;

/// <summary>Owns Azure DevOps preferences independently of their storage implementation.</summary>
public interface IAdoSettingsService
{
    /// <summary>Returns validated preferences or their unconfigured defaults.</summary>
    ValueTask<AdoSettings> GetSettingsAsync(CancellationToken cancellationToken);
    /// <summary>Validates the complete edit before replacing saved preferences.</summary>
    ValueTask<AdoSettings> SaveSettingsAsync(Uri? organizationUrl, string commentWritingStyle, CancellationToken cancellationToken);
}
