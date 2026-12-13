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
}
