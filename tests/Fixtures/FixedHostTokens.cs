using Epic.Infra.Hosted.SignIn;

namespace Epic.Testing;

/// <summary>
/// A token source with a fixed token and a fixed answer to a renewal, both of one sign-in. It keeps which tokens were
/// handed in as refused. A test of a retry after renewal can make that renewal current.
/// </summary>
internal sealed class FixedHostTokens(string? current, string? renewed = null, bool keepRenewal = false) : IHostAccessTokens
{
    private const string SignIn = "sign-in-one";
    private string? _current = current;

    /// <summary>
    /// Gets the tokens that callers reported as refused, in order.
    /// </summary>
    internal List<string> Refused { get; } = [];

    public ValueTask<HostAccess?> CurrentAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult(_current is null ? null : new HostAccess(_current, SignIn));

    public ValueTask<HostAccess?> RenewAsync(HostAccess refused, CancellationToken cancellationToken)
    {
        Refused.Add(refused.Token);
        if (keepRenewal)
        {
            _current = renewed;
        }

        return ValueTask.FromResult(renewed is null ? null : new HostAccess(renewed, refused.SignIn));
    }
}
