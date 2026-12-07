using Epic.Designer.Contracts;
using ModelContextProtocol;

namespace Epic.Modules.Designer;

/// <summary>
/// Forwards the stages of a provider-backed Designer operation to the MCP progress of the tool call.
/// </summary>
/// <remarks>
/// The SDK binds the tool's progress to the progress token of the request and drops every report when the request
/// carries none, so a caller that did not ask for progress receives no notification. A report is forwarded on the
/// calling thread, in order, without a synchronization context.
/// </remarks>
/// <param name="target">The progress the SDK bound to the tool call.</param>
internal sealed class DesignerToolProgress(IProgress<ProgressNotificationValue> target) : IProgress<DesignerProgress>
{
    /// <summary>
    /// Sends one stage as a progress notification with its count, total and message.
    /// </summary>
    /// <param name="value">The stage the operation reached.</param>
    public void Report(DesignerProgress value)
    {
        ArgumentNullException.ThrowIfNull(value);
        target.Report(new ProgressNotificationValue { Progress = value.Completed, Total = value.Total, Message = value.Message });
    }
}
