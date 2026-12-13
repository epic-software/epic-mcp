using Epic.Index.Lists;
using ModelContextProtocol;

namespace Epic.Modules.Index.Paging;

/// <summary>
/// Forwards the pages of a list read to the MCP progress of the tool call.
/// </summary>
/// <remarks>
/// The SDK binds the progress of a tool to the progress token of the request and drops every report when the request
/// carries none, so a caller that did not ask for progress receives no notification. A storage that gives its list in
/// one read reports nothing, so a list of the local storage sends none either. The number of pages is the progress:
/// it only rises, and it has no total, because a storage that answers in pages does not say how many follow.
/// </remarks>
/// <param name="target">The progress the SDK bound to the tool call.</param>
internal sealed class IndexListToolProgress(IProgress<ProgressNotificationValue> target) : IProgress<IndexListProgress>
{
    /// <summary>
    /// Sends one page as a progress notification with the number of pages and of entries read so far.
    /// </summary>
    /// <param name="value">How far the read has come.</param>
    public void Report(IndexListProgress value) => target.Report(new ProgressNotificationValue
    {
        Progress = value.Pages,
        Message = $"Read {value.Entries} {(value.Entries == 1 ? "entry" : "entries")} of the list in {value.Pages} {(value.Pages == 1 ? "page" : "pages")}."
    });
}
