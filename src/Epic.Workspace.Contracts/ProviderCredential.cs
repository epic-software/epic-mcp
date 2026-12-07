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
public sealed class ProviderCredential
{
    /// <summary>
    /// Validates the input once so both grants apply the same token rules.
    /// </summary>
    public ProviderCredential(string provider, ProviderGrant grant, string? token, string? variable = null)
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
    public string Fingerprint { get; }

    /// <summary>
    /// Distinguishes a refused credential from one that has never been configured.
    /// </summary>
    internal bool IsInvalid { get; }

    /// <summary>
    /// Gives only provider access code the value needed to authenticate.
    /// </summary>
    internal string? Secret { get; }

    /// <inheritdoc />
    public override string ToString()
    {
        string state = IsInvalid ? "Invalid" : IsAnonymous ? "Anonymous" : Secret is null ? "Missing" : "Configured";
        return $"{Provider} {Grant} {state}";
    }
}
