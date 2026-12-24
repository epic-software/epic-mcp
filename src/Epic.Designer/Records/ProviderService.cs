using System.Security.Cryptography;
using System.Text;
using Epic.Designer.Contracts;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Identifies a provider service by its name and address, where no provider connection stands behind it.
/// </summary>
/// <remarks>
/// Every PC has its own ID for its connection to the same service. The identity here is derived from what the
/// connections have in common, so what two PCs register for one repository or work item is one row on their host.
/// </remarks>
internal static class ProviderService
{
    private const int MaximumLabel = 400;
    private const int MaximumText = 4000;

    /// <summary>
    /// Derives the identity of a service. The spelling of the address in case or with a slash at its end does not count.
    /// </summary>
    internal static Guid IdentityOf(string provider, Uri serviceUrl)
    {
        string service = provider + "\n" + serviceUrl.AbsoluteUri.TrimEnd('/').ToLowerInvariant();
        return new(SHA256.HashData(Encoding.UTF8.GetBytes(service)).AsSpan(0, 16), bigEndian: true);
    }

    /// <summary>
    /// Requires a provider that Designer knows and an address that carries no credentials.
    /// </summary>
    internal static void Require(string? provider, Uri? serviceUrl)
    {
        if (provider is not ("GitHub" or "AzureDevOps"))
        {
            throw new DesignerValidationException("Choose GitHub or AzureDevOps as the provider.");
        }

        if (!HostedServiceAddress.IsCleanHttps(serviceUrl) || !serviceUrl.IsDefaultPort || serviceUrl.AbsoluteUri.Length > MaximumText)
        {
            throw new DesignerValidationException("The service URL must be an HTTPS address without credentials, a port, a query or a fragment.");
        }
    }

    /// <summary>
    /// Gives the name that the identity of a hosted repository has for a provider. A connection, a credential and a work
    /// item say GitHub and AzureDevOps; a repository, and so a Git source in every storage, says github and ado.
    /// </summary>
    /// <param name="provider">A provider that <see cref="Require"/> admitted.</param>
    internal static string OfRepository(string provider) => provider == "GitHub" ? "github" : "ado";

    /// <summary>
    /// Requires a label of bounded length, such as an ID or a name at the provider.
    /// </summary>
    internal static string Label(string? value, string label) => Bounded(value, label, MaximumLabel);

    /// <summary>
    /// Requires a text of bounded length, such as a title.
    /// </summary>
    internal static string Text(string? value, string label) => Bounded(value, label, MaximumText);

    private static string Bounded(string? value, string label, int maximum)
    {
        string text = DesignerRules.Text(value, label);
        return text.Length <= maximum && !text.Any(char.IsControl)
            ? text
            : throw new DesignerValidationException($"{label} must be at most {maximum} characters without control characters.");
    }
}
