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
    /// Gives the access token to send now.
    /// </summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The token, or <see langword="null"/> when the person has to sign in first.</returns>
    ValueTask<string?> CurrentAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Gives a new access token after the host refused one.
    /// </summary>
    /// <param name="refused">The token that the host refused.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>A token other than the refused one, or <see langword="null"/> when the person has to sign in again.</returns>
    ValueTask<string?> RenewAsync(string refused, CancellationToken cancellationToken);
}
