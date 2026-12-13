namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// One text as a host gave it, with the tag that names it.
/// </summary>
/// <param name="Path">The path the text was read from.</param>
/// <param name="EntityTag">The strong entity tag the host gave the text, in its quoted form.</param>
/// <param name="Text">The text, without a byte order mark.</param>
internal sealed record KeptText(string Path, string EntityTag, string Text)
{
    /// <summary>
    /// Gets the memory the entry takes, in bytes: its three strings in UTF-16.
    /// </summary>
    internal long Bytes { get; } = sizeof(char) * ((long)Path.Length + EntityTag.Length + Text.Length);
}
