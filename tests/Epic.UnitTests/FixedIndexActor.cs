using Epic.Index;

namespace Epic.UnitTests;

/// <summary>
/// Names one account as the actor of every write.
/// </summary>
/// <param name="current">The account.</param>
internal sealed class FixedIndexActor(string current) : IIndexActor
{
    public string? Current { get; } = current;
}
