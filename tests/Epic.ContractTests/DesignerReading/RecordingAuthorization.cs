using System.Collections.Concurrent;
using Epic.Mcp;

namespace Epic.ContractTests.DesignerReading;

/// <summary>
/// Permits every action and records the actions a tool demands, in the order it demands them.
/// </summary>
internal sealed class RecordingAuthorization : ICapabilityAuthorization
{
    private readonly ConcurrentQueue<string> _demanded = new();

    /// <summary>
    /// The actions demanded so far.
    /// </summary>
    internal IReadOnlyList<string> Demanded => [.. _demanded];

    /// <inheritdoc />
    public bool Allows(string action) => true;

    /// <inheritdoc />
    public void Demand(string action) => _demanded.Enqueue(action);
}
