using Epic.Infra.Hosted.SignIn;

namespace Epic.Testing;

/// <summary>
/// A token source with a fixed token and a fixed answer to a renewal. It keeps which tokens were handed in as refused.
/// </summary>
internal sealed class FixedHostTokens(string? current, string? renewed = null) : IHostAccessTokens
{
    /// <summary>
    /// Gets the tokens that callers reported as refused, in order.
    /// </summary>
    internal List<string> Refused { get; } = [];

    public ValueTask<string?> CurrentAsync(CancellationToken cancellationToken) => ValueTask.FromResult(current);

    public ValueTask<string?> RenewAsync(string refused, CancellationToken cancellationToken)
    {
        Refused.Add(refused);
        return ValueTask.FromResult(renewed);
    }
}
