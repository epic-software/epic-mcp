namespace Epic.Index.Lists;

/// <summary>
/// Reports how far the read of a list has come, so a caller is not left waiting in silence while a storage that is
/// reached over a network gives the list in pages.
/// </summary>
/// <remarks>
/// A storage that gives a list in one read reports nothing. Neither number has a total: a storage that answers in pages
/// does not say how many follow.
/// </remarks>
/// <param name="Pages">The pages read so far, from 1.</param>
/// <param name="Entries">The entries those pages hold together.</param>
public readonly record struct IndexListProgress(int Pages, int Entries);
