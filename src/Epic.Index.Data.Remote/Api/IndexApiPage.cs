namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// What local Epic needs to know of a page to go on: how many entries it holds and which page follows.
/// </summary>
/// <param name="Entries">The number of entries of the page, over its lists.</param>
/// <param name="Next">The cursor of the page that follows, or <see langword="null"/> for the last page.</param>
internal readonly record struct IndexApiPage(int Entries, string? Next);
