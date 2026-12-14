namespace Epic.Infra.Hosted.SignIn;

/// <summary>
/// The access token to send to the host, together with the sign-in that it comes from.
/// </summary>
/// <remarks>
/// <para>
/// A request is sent as one sign-in. When its token is about to expire, or the host refuses it, the request may be sent
/// with another token of that same sign-in, and never with the token of a later one: whoever signed in since can be
/// somebody else. The name of the sign-in is what tells the two apart.
/// </para>
/// <para>
/// It is a class and not a record, so that no generated text form can put the token in a log.
/// </para>
/// </remarks>
public sealed class HostAccess
{
    /// <summary>
    /// Creates the access.
    /// </summary>
    /// <param name="token">The access token.</param>
    /// <param name="signIn">The name of the sign-in that the token comes from, if the sign-in has one.</param>
    public HostAccess(string token, string? signIn)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        Token = token;
        SignIn = signIn;
    }

    /// <summary>
    /// Gets the access token. It is a secret: it goes into the request to the host and nowhere else.
    /// </summary>
    public string Token { get; }

    /// <summary>
    /// Gets the name of the sign-in that the token comes from: the same after every renewal, and another one after
    /// the person signed in again. It is no secret. A sign-in that was kept before sign-ins had a name has none. Two of
    /// those count as the same sign-in only while their token is the same.
    /// </summary>
    public string? SignIn { get; }

    /// <summary>
    /// Compares the identity without treating two unnamed credentials as one person.
    /// </summary>
    internal bool IsSameSignIn(string token, string? signIn) =>
        string.Equals(SignIn, signIn, StringComparison.Ordinal)
        && (SignIn is not null || string.Equals(Token, token, StringComparison.Ordinal));
}
