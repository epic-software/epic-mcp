namespace Epic.Infra.Hosted.SignIn.Cache;

/// <summary>
/// The sign-in of one person at one host, as it is kept between runs of local Epic. The two tokens are secrets.
/// </summary>
/// <param name="Host">The address of the host that the tokens are for.</param>
/// <param name="ClientId">The client ID that the tokens were issued to.</param>
/// <param name="AccessToken">The token that requests to the host carry.</param>
/// <param name="RefreshToken">The token that obtains a new access token, if the authorization server gave one.</param>
/// <param name="ExpiresAt">When the access token stops being valid, if the authorization server said so.</param>
/// <param name="TokenEndpoint">Where the refresh token is exchanged. It was checked when the person signed in.</param>
/// <param name="SignIn">
/// The name of this sign-in: made when the person signs in and kept by every renewal, so it tells a renewed sign-in
/// from a new one, which can be of another person. It is no secret. A sign-in that a build before this name kept has
/// none.
/// </param>
public sealed record HostTokens(string Host, string ClientId, string AccessToken, string? RefreshToken, DateTimeOffset? ExpiresAt,
    Uri TokenEndpoint, string? SignIn)
{
    /// <summary>Same-origin revocation endpoint advertised by the selected Epic issuer, if any.</summary>
    public Uri? RevocationEndpoint { get; init; }

    /// <summary>
    /// Describes the sign-in without its tokens, so that it can appear in a log or a message.
    /// </summary>
    /// <returns>The host and the expiry.</returns>
    public override string ToString() => $"sign-in for {Host}, valid until {ExpiresAt?.ToString("u", System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}";
}
