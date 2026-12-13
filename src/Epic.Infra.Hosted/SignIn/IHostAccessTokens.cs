using Epic.Infra.Hosted.Http;

namespace Epic.Infra.Hosted.SignIn;

/// <summary>
/// Supplies the access token of the signed-in person for the configured host.
/// </summary>
/// <remarks>
/// An implementation never opens a browser and never asks the person anything: the process that an MCP client starts
/// has nobody watching it. A token it returns is a secret. It goes into the request to the host and nowhere else.
/// </remarks>
public interface IHostAccessTokens
{
    /// <summary>
    /// Gives the access token to send now, with the sign-in that it comes from.
    /// </summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>
    /// An access of the sign-in that is kept when this is called, or <see langword="null"/> when the person has to sign in
    /// first.
    /// </returns>
    /// <exception cref="HostUnavailableException">
    /// The token had to be renewed first, and by the time it could be, the person had signed in again, so the sign-in that
    /// is kept now is another one (<see cref="HostUnavailableReason.SignInChanged"/>). The request was started as the
    /// earlier sign-in and is not sent as this one. Or the sign-in could not be renewed or read now.
    /// </exception>
    ValueTask<HostAccess?> CurrentAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Gives another access token of the same sign-in after the host refused one.
    /// </summary>
    /// <param name="refused">The access that the host refused.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>
    /// An access of the sign-in that <paramref name="refused"/> comes from, with another token than the refused one, or
    /// <see langword="null"/> when there is none, so the person has to sign in again.
    /// </returns>
    /// <exception cref="HostUnavailableException">
    /// The person signed in again since <paramref name="refused"/> was given, so the sign-in that is kept now is
    /// another one (<see cref="HostUnavailableReason.SignInChanged"/>). A request that was sent as the earlier sign-in
    /// is not sent again as this one. Or the sign-in could not be renewed or read now.
    /// </exception>
    ValueTask<HostAccess?> RenewAsync(HostAccess refused, CancellationToken cancellationToken);
}
