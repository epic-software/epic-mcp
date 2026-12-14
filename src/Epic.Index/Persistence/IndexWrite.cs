namespace Epic.Index;

/// <summary>
/// Carries the answer of one write and whether it staged anything to commit.
/// </summary>
/// <typeparam name="T">The type of the answer.</typeparam>
/// <param name="Value">The answer for the caller.</param>
/// <param name="HasWrite">
/// False for a replay or a refusal: the unit then ends without a commit, so nothing that was staged is kept.
/// </param>
public readonly record struct IndexWrite<T>(T Value, bool HasWrite);
