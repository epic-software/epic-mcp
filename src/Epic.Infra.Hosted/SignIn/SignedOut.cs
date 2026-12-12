namespace Epic.Infra.Hosted.SignIn;

/// <summary>
/// The token source of an installation where nobody signed in: it has no token and cannot get one.
/// </summary>
internal sealed class SignedOut : IHostAccessTokens
{
    public ValueTask<string?> CurrentAsync(CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);

    public ValueTask<string?> RenewAsync(string refused, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);
}
