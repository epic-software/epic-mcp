namespace Epic.Index;

/// <summary>
/// One page of the dossiers of an index, as an API over the Index operations answers it.
/// </summary>
/// <param name="Dossiers">The dossiers of this page.</param>
/// <param name="Next">The cursor of the page that follows, or <see langword="null"/> when no entry follows.</param>
public sealed record IndexDossiersPage(IReadOnlyList<DossierEntry> Dossiers, string? Next = null);
