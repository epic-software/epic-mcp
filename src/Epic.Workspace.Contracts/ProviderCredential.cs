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
/// Carries a credential to the transport while keeping its secret out of diagnostics.
/// </summary>
/// <remarks>
/// Only provider access code creates a credential, so the provider and the grant it carries are a decision of
/// the credential source and never a label a caller chose. An instance is immutable and safe on any thread.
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
    {
        Provider = provider;
        Grant = grant;
        bool missing = string.IsNullOrWhiteSpace(token);
        IsInvalid = !missing && token!.Any(character => char.IsControl(character) || !char.IsAscii(character));
        Secret = IsInvalid || missing ? null : token;
        MissingVariable = grant == ProviderGrant.Host && Secret is null && !IsInvalid ? variable : null;
        Fingerprint = Secret is null ? string.Empty : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Secret)))[..16];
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
    /// Indicates that the workspace grant permits a public read.
    /// </summary>
    public bool IsAnonymous => Grant == ProviderGrant.Workspace && Secret is null && !IsInvalid;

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
        string state = IsInvalid ? "Invalid" : IsAnonymous ? "Anonymous" : Secret is null ? "Missing" : "Configured";
        return $"{Provider} {Grant} {state}";
    }
}
