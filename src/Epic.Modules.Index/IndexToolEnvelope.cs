using Epic.Index;
using Epic.Mcp;

namespace Epic.Modules.Index;

/// <summary>
/// Applies the Index module's one failure policy to every tool.
/// </summary>
internal static class IndexToolEnvelope
{
    /// <summary>
    /// Shares the permission step and the classification of failures between the tools and the pipeline of typed requests.
    /// </summary>
    internal static ModuleInvocation Invocation { get; } = new(IndexFailures.DeniedMessage, IndexFailures.Classify);

    /// <summary>
    /// Shares the boundary for admitted input, conflicts and classified storage failures.
    /// </summary>
    internal static ToolEnvelope Instance { get; } = new(Invocation);

    /// <summary>
    /// Serves the writes of the tools that take a storage. It differs from <see cref="Instance"/> in what a caller is
    /// told who may not write to the host: such a tool can still write to this PC.
    /// </summary>
    internal static ToolEnvelope WriteByStorage { get; } = new(IndexFailures.DeniedMessage, ClassifyWriteByStorage);

    /// <summary>
    /// Classifies a failure of a write by a tool that takes a storage.
    /// </summary>
    /// <remarks>
    /// Only such a tool can point a caller who may not write to the host at this PC: the same call with another
    /// storage works. A publish has no storage to name, so it gets the shorter message of <see cref="IndexFailures.Classify"/>.
    /// </remarks>
    /// <param name="error">The failure.</param>
    /// <returns>The failure kind and message, or <see langword="null"/> for a failure that Index does not know.</returns>
    private static ModuleOperationFailure? ClassifyWriteByStorage(Exception error) =>
        error is CapabilityDeniedException { Action: IndexActions.Share }
            ? new(ModuleFailure.Forbidden, IndexFailures.ShareDenied + " A write with storage local is still possible.", error)
            : IndexFailures.Classify(error);
}
