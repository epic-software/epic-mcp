namespace Epic.Workspace.Contracts;

/// <summary>
/// Selects the folder of a hosted repository to list and bounds the answer.
/// </summary>
/// <param name="Path">
/// The forward-slash path of the folder in the repository, without a leading or trailing slash. An empty path
/// is the root. A path with an empty, <c>.</c> or <c>..</c> segment, a backslash or a control character, and a
/// path longer than <see cref="MaximumPathLength"/>, is refused as <see cref="WorkspaceProviderFailure.InvalidRequest"/>.
/// </param>
/// <param name="Recursive">
/// True to read every entry below the folder, false to read only the entries directly in it.
/// </param>
/// <param name="SizeLimit">
/// The largest answer of the provider accepted for the entries, in bytes, from 1 to <see cref="MaximumSizeLimit"/>.
/// Another value is refused as <see cref="WorkspaceProviderFailure.InvalidRequest"/>. A larger tree fails as
/// <see cref="WorkspaceProviderFailure.Unavailable"/> however often it is read, and can be read folder by
/// folder instead.
/// </param>
public sealed record HostedTreeRequest(string Path, bool Recursive, int SizeLimit)
{
    /// <summary>
    /// The largest size limit a request may state: 64 MiB.
    /// </summary>
    public const int MaximumSizeLimit = 64 * 1024 * 1024;

    /// <summary>
    /// The longest folder path a request may state, in characters.
    /// </summary>
    public const int MaximumPathLength = 4096;
}
