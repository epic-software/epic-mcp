using Epic.Infra.Hosted.SignIn;
using Epic.Testing;

namespace Epic.ContractTests.LocalCopy;

/// <summary>
/// The sign-in on this PC. A test decides for each request which sign-in it goes out with. The host takes the token of
/// every one of them, so only local Epic can notice that somebody else signed in.
/// </summary>
internal sealed class PersonOnThisPc : IHostAccessTokens
{
    /// <summary>
    /// Gets or sets what gives the name of the sign-in that is current when a request is sent.
    /// </summary>
    internal Func<string?> SignIn { get; set; } = () => "first";

    /// <inheritdoc/>
    public ValueTask<HostAccess?> CurrentAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<HostAccess?>(new HostAccess(ConnectedIndex.Token, SignIn()));

    /// <inheritdoc/>
    public ValueTask<HostAccess?> RenewAsync(HostAccess refused, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("The host refuses no token of this sign-in.");
}
