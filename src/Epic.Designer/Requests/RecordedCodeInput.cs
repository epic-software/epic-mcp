namespace Epic.Designer.Requests;

/// <summary>
/// One code location of a complete assessment, as a PC read it at the provider.
/// </summary>
/// <param name="RelativePath">Path of the file in the repository.</param>
/// <param name="StartLine">First line of the range, from 1.</param>
/// <param name="EndLine">Last line of the range, inclusive.</param>
/// <param name="Explanation">Why this code is evidence for the assessment.</param>
/// <param name="LastChangedCommit">Full ID of the last commit that changed the file.</param>
/// <param name="ArchiveEntryPath">Path of the entry inside a ZIP package; left out for an ordinary file.</param>
/// <param name="Excerpt">The exact text of the lines. Left out when the sender keeps the text; an empty text is an empty selection.</param>
public sealed record RecordedCodeInput(string RelativePath, int StartLine, int EndLine, string Explanation, string LastChangedCommit,
    string? ArchiveEntryPath = null, string? Excerpt = null);
