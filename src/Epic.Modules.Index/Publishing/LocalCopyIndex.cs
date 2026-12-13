using System.ComponentModel;
using Epic.Index;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Declares how a result of a view tool names the index it speaks of: by what pairs the two places.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the index, in both places.</param>
/// <param name="ShortKey">Key of the index within the workspace, in both places.</param>
internal sealed record LocalCopyIndex(
    [property: Description("ID of the workspace that owns the index, on this PC and on the host.")] Guid WorkspaceId,
    [property: Description("Key of the index within the workspace, on this PC and on the host.")] string ShortKey)
{
    /// <summary>
    /// Projects the index of a comparison or a run.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <returns>The index as a result names it.</returns>
    internal static LocalCopyIndex From(IndexDestination index)
    {
        ArgumentNullException.ThrowIfNull(index);
        return new(index.WorkspaceId, index.ShortKey);
    }
}
