namespace Epic.Index;

/// <summary>
/// Holds the rules for attaching an uploaded document to a dossier.
/// </summary>
public static class DossierSourceRules
{
    /// <summary>
    /// The folder that gets a source whose upload names none. It is made with its first document.
    /// </summary>
    public const string DefaultFolder = "Dossier sources";

    /// <summary>
    /// Refuses an upload whose executive summary does not go with the one the dossier has.
    /// </summary>
    /// <param name="current">The executive summary of the current revision. Blank when the dossier has none.</param>
    /// <param name="given">The executive summary the upload carries, or null when it carries none.</param>
    /// <returns>The refusal, or null when the upload may attach its document.</returns>
    /// <remarks>A dossier without a summary gets one with its first source. A dossier with one keeps it.</remarks>
    public static UploadRejection? RefusalOfSummary(string current, string? given)
    {
        if (string.IsNullOrWhiteSpace(current))
        {
            return given is null ? new UploadRejection.Conflict("Add an executive summary to upload dossier sources.") : null;
        }

        return given is not null && current != given
            ? new UploadRejection.Conflict("The dossier already has a different executive summary. Reopen it before uploading.")
            : null;
    }

    /// <summary>
    /// Gives the executive summary of the revision that attaches the upload.
    /// </summary>
    /// <param name="current">The executive summary of the current revision. Blank when the dossier has none.</param>
    /// <param name="given">The executive summary the upload carries. Not null when <paramref name="current"/> is blank.</param>
    /// <returns>The summary the dossier has, or the given one when it has none.</returns>
    public static string SummaryAfter(string current, string? given) =>
        string.IsNullOrWhiteSpace(current)
            ? given ?? throw new ArgumentNullException(nameof(given))
            : current;
}
