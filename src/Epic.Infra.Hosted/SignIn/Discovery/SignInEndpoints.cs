namespace Epic.Infra.Hosted.SignIn.Discovery;

/// <summary>
/// Where and for what a person signs in to use a host. Every value passed the checks of <see cref="HostSignInDiscovery"/>.
/// </summary>
/// <param name="Issuer">The identifier of the authorization server.</param>
/// <param name="AuthorizationEndpoint">The page where the person signs in.</param>
/// <param name="TokenEndpoint">Where a code or a refresh token is exchanged for tokens.</param>
/// <param name="Scopes">The scopes that the host asks local Epic to request.</param>
/// <param name="NamesIssuerInAnswer">Whether the authorization server states its identifier in the answer to the sign-in page.</param>
internal sealed record SignInEndpoints(string Issuer, Uri AuthorizationEndpoint, Uri TokenEndpoint, IReadOnlyList<string> Scopes,
    bool NamesIssuerInAnswer)
{
    // Only the Epic issuer profile requires RFC 8707. Other providers may reject the parameter.
    internal Uri? RevocationEndpoint { get; init; }
    internal string? Resource { get; init; }
}
