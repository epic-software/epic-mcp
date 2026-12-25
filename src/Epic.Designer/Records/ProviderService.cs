using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Epic.Designer.Contracts;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Admits what a PC sends about a provider, and gives a provider service an identity where no provider connection
/// stands behind it.
/// </summary>
/// <remarks>
/// A host asks no provider, so it cannot tell whether a repository or a work item exists. It checks what the values say
/// about each other: the service is one that the named provider has, and every address belongs to that service.
/// </remarks>
internal static class ProviderService
{
    private const string GitHub = "GitHub";
    private const string AzureDevOps = "AzureDevOps";

    /// <summary>
    /// Gives a service an identity that every PC and every workspace derives alike. It takes the place of the ID of a
    /// provider connection, which exists on one PC only.
    /// </summary>
    /// <param name="provider">GitHub or AzureDevOps.</param>
    /// <param name="serviceUrl">Base URL of the provider.</param>
    /// <returns>The identity: the same for every address of the same service.</returns>
    internal static Guid IdentityOf(string provider, Uri serviceUrl)
    {
        Uri address = HostedServiceAddress.Normalize(provider, serviceUrl) ?? serviceUrl;
        string service = provider + "\n" + address.AbsoluteUri.TrimEnd('/').ToLowerInvariant();
        return new(SHA256.HashData(Encoding.UTF8.GetBytes(service)).AsSpan(0, 16), bigEndian: true);
    }

    /// <summary>
    /// Requires a service that the named provider has.
    /// </summary>
    /// <param name="provider">The name of the provider.</param>
    /// <param name="serviceUrl">Base URL of the provider.</param>
    /// <returns>The one address of the service: <c>https://github.com/</c> or <c>https://dev.azure.com/{organization}</c>.</returns>
    /// <exception cref="DesignerValidationException">The provider is unknown, or has no service at the address.</exception>
    internal static Uri Require(string? provider, Uri? serviceUrl)
    {
        if (provider is not (GitHub or AzureDevOps))
        {
            throw new DesignerValidationException("Choose GitHub or AzureDevOps as the provider.");
        }

        Uri service = HostedServiceAddress.Normalize(provider, serviceUrl)
            ?? throw new DesignerValidationException("The service URL must be https://github.com for GitHub, or that of an organization of Azure " +
                "DevOps Services, such as https://dev.azure.com/your-organization, for AzureDevOps.");
        return provider == GitHub ? service : new Uri(service.AbsoluteUri.TrimEnd('/'));
    }

    /// <summary>
    /// Admits a resolved repository whose values belong together, in the one form that identifies it.
    /// </summary>
    /// <param name="source">The repository as it was sent.</param>
    /// <returns>The repository with the canonical service, organization and repository ID.</returns>
    /// <exception cref="DesignerValidationException">A value is no value of the provider, or contradicts another.</exception>
    internal static ResolvedGitSource Admit(ResolvedGitSource source)
    {
        Uri service = Require(source.Provider, source.ServiceUrl);
        string locator = StoredText.Label(source.RepositoryLocator, "Repository locator");
        string[] parts = locator.Split('/');
        if (parts.Length != 2 || !parts.All(part => IsSegment(source.Provider, part)))
        {
            throw new DesignerValidationException("The repository locator must be owner/repository at GitHub or project/repository at Azure DevOps.");
        }

        if (StoredText.Label(source.RepositoryName, "Repository name") != parts[1])
        {
            throw new DesignerValidationException("The repository name must be the last part of the repository locator.");
        }

        string organization = source.Provider == GitHub ? service.AbsoluteUri + Lower(parts[0]) : service.AbsoluteUri;
        if (!StoredText.Label(source.ProviderOrganization, "Organization").TrimEnd('/').Equals(organization, StringComparison.OrdinalIgnoreCase))
        {
            throw new DesignerValidationException($"The organization of this repository must be its address at the provider: {organization}.");
        }

        return source with
        {
            ServiceUrl = service,
            ProviderOrganization = organization,
            NativeRepositoryId = NativeId(source.Provider, StoredText.Label(source.NativeRepositoryId, "Repository ID")),
            RepositoryLocator = locator,
            RepositoryName = parts[1]
        };
    }

    /// <summary>
    /// Admits a resolved work item whose address is the one that its provider gives an item with that ID.
    /// </summary>
    /// <param name="item">The item as it was sent.</param>
    /// <returns>The item with the canonical service and address.</returns>
    /// <exception cref="DesignerValidationException">A value is no value of the provider, or contradicts another.</exception>
    internal static ResolvedWorkItem Admit(ResolvedWorkItem item)
    {
        Uri service = Require(item.Provider, item.ServiceUrl);
        if (item.Provider != AzureDevOps)
        {
            // Epic resolves no work item at GitHub on any PC, so nobody can have read one.
            throw new DesignerValidationException("Work items can be linked from Azure DevOps only.");
        }

        WorkItemSummary summary = item.Item;
        string id = StoredText.Label(summary.ExternalId, "Work-item ID");
        if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < 1 || id[0] == '0')
        {
            throw new DesignerValidationException("The work-item ID must be a positive whole number without leading zeros.");
        }

        string key = StoredText.Label(summary.DisplayKey, "Work-item key");
        if (key != id && key != "#" + id)
        {
            throw new DesignerValidationException("The work-item key must be the work-item ID, with or without a # before it.");
        }

        string organization = service.Segments[^1];
        if (!StoredText.Label(summary.Organization, "Organization").Equals(organization, StringComparison.OrdinalIgnoreCase))
        {
            throw new DesignerValidationException($"The organization of this work item must be the one of its service: {organization}.");
        }

        return new(item.Provider, service, new(id, key, StoredText.Label(summary.Title, "Work-item title"),
            AddressOf(service, summary.Url, id), organization));
    }

    /// <summary>
    /// Names the provider as the identity of a hosted repository does, which is how a source is stored everywhere.
    /// </summary>
    /// <param name="provider">GitHub or AzureDevOps.</param>
    /// <returns><c>github</c> or <c>ado</c>.</returns>
    internal static string OfRepository(string provider) => provider == GitHub ? "github" : "ado";

    // A reader opens this address, so it is built here. Only the project comes from the sender.
    private static Uri AddressOf(Uri service, Uri? sent, string id)
    {
        string prefix = service.AbsoluteUri + "/";
        string suffix = "/_workitems/edit/" + id;
        if (HostedServiceAddress.IsCleanHttps(sent) && sent.AbsoluteUri is { Length: <= StoredText.MaximumAddress } address
            && address.Length > prefix.Length + suffix.Length && address.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && address.EndsWith(suffix, StringComparison.Ordinal))
        {
            string project = Uri.UnescapeDataString(address[prefix.Length..^suffix.Length]);
            if (IsSegment(AzureDevOps, project))
            {
                return new Uri(prefix + Uri.EscapeDataString(StoredText.Label(project, "Project")) + suffix);
            }
        }

        throw new DesignerValidationException($"The address of the work item must be {prefix}{{project}}{suffix}.");
    }

    private static bool IsSegment(string provider, string value) => !string.IsNullOrWhiteSpace(value) && value is not ("." or "..")
        && (provider == GitHub
            ? value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.')
            : !value.AsSpan().ContainsAny('/', '\\'));

    // One repository has one ID, however its digits or letters are written.
    private static string NativeId(string provider, string value) => provider == GitHub
        ? long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long number) && number > 0
            ? number.ToString(CultureInfo.InvariantCulture)
            : throw new DesignerValidationException("The repository ID at GitHub must be a positive whole number.")
        : Guid.TryParse(value, out Guid id) && id != Guid.Empty
            ? id.ToString("D")
            : throw new DesignerValidationException("The repository ID at Azure DevOps must be a UUID.");

    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "GitHub addresses an owner in lower case.")]
    private static string Lower(string value) => value.ToLowerInvariant();
}
