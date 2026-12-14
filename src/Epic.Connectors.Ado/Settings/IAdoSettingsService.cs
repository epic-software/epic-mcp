using Epic.Configuration;

namespace Epic.Connectors.Ado.Settings;

/// <summary>
/// Reads and saves the Azure DevOps preferences, independent of where they are stored.
/// </summary>
public interface IAdoSettingsService
{
    /// <summary>
    /// Reads the saved preferences.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read on behalf of the caller.</param>
    /// <returns>
    /// The preferences. A value that was never saved, or that is stored in a form that cannot be used, counts as
    /// not configured: no organization, an empty writing style.
    /// </returns>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    ValueTask<AdoSettings> GetSettingsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Validates both preferences and then replaces the saved ones. Nothing is saved when one of them is refused.
    /// </summary>
    /// <param name="organizationUrl">The organization, or <see langword="null"/> to choose none.</param>
    /// <param name="commentWritingStyle">The instructions for writing comments. Empty for none.</param>
    /// <param name="cancellationToken">Cancels the save on behalf of the caller.</param>
    /// <returns>The preferences as they are saved now.</returns>
    /// <exception cref="ConfigurationRequestException">
    /// <paramref name="organizationUrl"/> is no Azure DevOps Services organization address, or
    /// <paramref name="commentWritingStyle"/> is longer than
    /// <see cref="AdoSettings.MaximumCommentWritingStyleLength"/> characters.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="commentWritingStyle"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    ValueTask<AdoSettings> SaveSettingsAsync(Uri? organizationUrl, string commentWritingStyle, CancellationToken cancellationToken);
}
