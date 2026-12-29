using Epic.Designer.Contracts;

namespace Epic.Designer;

/// <summary>
/// Bounds the texts of an assessment that other people read on a host.
/// </summary>
/// <remarks>
/// The host requires it of every sender. A PC asks it as well before it reads the provider, so that a person learns of a
/// text that is too long before the code is read. An assessment in the database of a PC has no such bounds.
/// </remarks>
internal static class RecordedText
{
    /// <summary>
    /// Requires every text of an admitted assessment to fit in a host's storage and to show as it is written.
    /// </summary>
    /// <param name="request">The assessment, as <see cref="EvidenceAdmission.Admit"/> gave it.</param>
    /// <returns>The same assessment.</returns>
    /// <exception cref="DesignerValidationException">A text is too long or has a character that is not admitted.</exception>
    internal static RecordImplementationUpdate Admit(RecordImplementationUpdate request)
    {
        StoredText.RequirePath(request.RefName, "The branch");
        foreach (CodeLocationInput location in request.Locations)
        {
            StoredText.RequirePath(location.RelativePath, "A file path");
            StoredText.RequirePath(location.ArchiveEntryPath, "An archive path");
            StoredText.Prose(location.Explanation, "Explanation");
        }

        return request with { Summary = StoredText.Prose(request.Summary, "Implementation summary"), Gaps = StoredText.OptionalProse(request.Gaps, "Gaps") };
    }
}
