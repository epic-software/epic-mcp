using System.Security.Cryptography;
using System.Text;

namespace Epic.Workspace.Contracts;

/// <summary>
/// Identifies the grant under which a provider request may authenticate.
/// </summary>
public enum ProviderGrant
{
    /// <summary>
    /// Uses an operator-configured credential for a host-level operation.
    /// </summary>
    Host,

    /// <summary>
    /// Requires approval for the workspace and its endpoint.
    /// </summary>
    Workspace
}

/// <summary>
/// Tells what a credential is, so a provider adapter can choose the routes that accept it.
/// </summary>
public enum ProviderCredentialKind
{
    /// <summary>
    /// A token that a person or an operator configured for the host. Without a token it reports the host
    /// setting that is missing.
    /// </summary>
    PersonalToken,

    /// <summary>
    /// A short-lived token that the provider issued to the host for one installation of its application.
    /// It sees the repositories of that installation and not those of a person.
    /// </summary>
    Installation,

    /// <summary>
    /// No token. A workspace read goes out without one and sees public content only.
    /// </summary>
    Anonymous
}

/// <summary>
/// Carries a credential to the transport while keeping its secret out of diagnostics.
/// </summary>
/// <remarks>
/// A credential source creates a credential through <see cref="PersonalToken"/>, <see cref="Installation"/>
/// or <see cref="Anonymous"/>, so the provider, the grant and the kind it carries are a decision of that
/// source. The token goes in and never comes out: no public member returns it or a value derived from it, and
/// a credential cannot be issued again under another grant. An instance is immutable and safe on any thread.
/// </remarks>
public sealed class ProviderCredential
{
    /// <summary>
    /// Validates the input once so both grants apply the same token rules.
    /// </summary>
    /// <param name="provider">The provider that issued the token, "GitHub" or "AzureDevOps".</param>
    /// <param name="grant">The reason the credential may be sent.</param>
    /// <param name="token">
    /// The token, or null or white space when none is configured. A token with a control or non-ASCII
    /// character is refused and never sent.
    /// </param>
    /// <param name="variable">The host setting to name when a host credential has no token, or null.</param>
    internal ProviderCredential(string provider, ProviderGrant grant, string? token, string? variable = null)
        : this(provider, grant, ProviderCredentialKind.PersonalToken, token, variable)
    {
    }

    private ProviderCredential(string provider, ProviderGrant grant, ProviderCredentialKind kind, string? token, string? variable)
    {
        Provider = provider;
        Grant = grant;
        bool missing = string.IsNullOrWhiteSpace(token);
        IsInvalid = !missing && token!.Any(character => char.IsControl(character) || !char.IsAscii(character));
        Secret = IsInvalid || missing ? null : token;
        MissingVariable = grant == ProviderGrant.Host && Secret is null && !IsInvalid ? variable : null;
        Fingerprint = Secret is null ? string.Empty : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Secret)))[..16];

        // A workspace read without a token is a public read, whatever the source meant to configure.
        Kind = grant == ProviderGrant.Workspace && Secret is null && !IsInvalid ? ProviderCredentialKind.Anonymous : kind;
    }

    /// <summary>
    /// Creates the credential of a token that a person or an operator configured.
    /// </summary>
    /// <param name="provider">The provider that issued the token, "GitHub" or "AzureDevOps".</param>
    /// <param name="grant">The reason the credential may be sent.</param>
    /// <param name="token">
    /// The token, or null or white space when none is configured. A token with a control or non-ASCII
    /// character is refused and never sent.
    /// </param>
    /// <param name="missingVariable">
    /// The host setting to name when a credential under <see cref="ProviderGrant.Host"/> has no token, or null.
    /// </param>
    /// <returns>
    /// A credential of kind <see cref="ProviderCredentialKind.PersonalToken"/>. Under
    /// <see cref="ProviderGrant.Workspace"/> and without a token it is the anonymous credential that
    /// <see cref="Anonymous"/> creates.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="provider"/> is null, empty or white space.</exception>
    public static ProviderCredential PersonalToken(string provider, ProviderGrant grant, string? token, string? missingVariable = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        return new(provider, grant, ProviderCredentialKind.PersonalToken, token, missingVariable);
    }

    /// <summary>
    /// Creates the credential of a token that the provider issued to the host for one installation of its
    /// application.
    /// </summary>
    /// <remarks>
    /// A host issues it for one provider connection of a workspace, so it is sent under
    /// <see cref="ProviderGrant.Workspace"/>. A host that could not obtain a token reports that failure itself:
    /// an installation credential without a token does not exist, because it would go out as a public read.
    /// </remarks>
    /// <param name="provider">The provider that issued the token, "GitHub" or "AzureDevOps".</param>
    /// <param name="token">
    /// The token. A token with a control or non-ASCII character is refused and never sent.
    /// </param>
    /// <returns>A credential of kind <see cref="ProviderCredentialKind.Installation"/>.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="provider"/> or <paramref name="token"/> is null, empty or white space. The message names
    /// the argument and never its value.
    /// </exception>
    public static ProviderCredential Installation(string provider, string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        return new(provider, ProviderGrant.Workspace, ProviderCredentialKind.Installation, token, variable: null);
    }

    /// <summary>
    /// Creates the credential of a workspace read that goes out without a token and sees public content only.
    /// </summary>
    /// <param name="provider">The provider the read goes to, "GitHub" or "AzureDevOps".</param>
    /// <returns>
    /// A credential of kind <see cref="ProviderCredentialKind.Anonymous"/> under
    /// <see cref="ProviderGrant.Workspace"/>.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="provider"/> is null, empty or white space.</exception>
    public static ProviderCredential Anonymous(string provider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        return new(provider, ProviderGrant.Workspace, ProviderCredentialKind.Anonymous, token: null, variable: null);
    }

    /// <summary>
    /// Restricts the credential to the provider that issued it.
    /// </summary>
    public string Provider { get; }

    /// <summary>
    /// Identifies why the credential may be sent.
    /// </summary>
    public ProviderGrant Grant { get; }

    /// <summary>
    /// Tells what the credential is: a configured token, a token of an installation, or no token.
    /// </summary>
    /// <value>
    /// The kind the credential source chose. A refused token keeps its kind, and a credential under
    /// <see cref="ProviderGrant.Host"/> without a token stays a <see cref="ProviderCredentialKind.PersonalToken"/>
    /// that reports <see cref="MissingVariable"/>.
    /// </value>
    public ProviderCredentialKind Kind { get; }

    /// <summary>
    /// Indicates that the workspace grant permits a public read.
    /// </summary>
    public bool IsAnonymous => Kind == ProviderCredentialKind.Anonymous;

    /// <summary>
    /// Identifies the missing host setting without disclosing its contents.
    /// </summary>
    public string? MissingVariable { get; }

    /// <summary>
    /// Distinguishes cached connections after credential rotation.
    /// </summary>
    /// <remarks>
    /// The value is derived from the token, so it stays with provider access code like the token itself.
    /// </remarks>
    /// <value>A short digest of the token, or an empty string when the credential carries none.</value>
    internal string Fingerprint { get; }

    /// <summary>
    /// Distinguishes a refused credential from one that has never been configured.
    /// </summary>
    internal bool IsInvalid { get; }

    /// <summary>
    /// Gives only provider access code the value needed to authenticate.
    /// </summary>
    internal string? Secret { get; }

    /// <summary>
    /// Tells whether a request may leave with this credential: with its token, or without one for a public
    /// read that a workspace approved.
    /// </summary>
    /// <value>
    /// <see langword="false"/> for a refused token and for a host credential without a token.
    /// </value>
    internal bool CanBeSent => Secret is not null || IsAnonymous;

    /// <summary>
    /// Tells whether the credential source issued this credential for a provider and a grant.
    /// </summary>
    /// <remarks>
    /// Every place that sends a credential asks this one question, so the rule cannot drift between them. A
    /// credential without a token is admitted too: whether a request may leave without one is a separate
    /// question, answered by <see cref="CanBeSent"/>.
    /// </remarks>
    /// <param name="provider">The provider of the request, compared exactly.</param>
    /// <param name="grant">The grant the request is sent under.</param>
    /// <returns>
    /// <see langword="true"/> when provider and grant match and the token was not refused.
    /// </returns>
    internal bool IsAdmittedFor(string provider, ProviderGrant grant) =>
        Provider == provider && Grant == grant && !IsInvalid;

    /// <inheritdoc />
    public override string ToString()
    {
        string state = IsInvalid ? "Invalid"
            : IsAnonymous ? "Anonymous"
            : Secret is null ? "Missing"
            : Kind == ProviderCredentialKind.Installation ? "Installation" : "Configured";
        return $"{Provider} {Grant} {state}";
    }
}
