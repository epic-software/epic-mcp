using System.Diagnostics.CodeAnalysis;

namespace Epic.Workspace.Contracts;

/// <summary>
/// Tells which provider, which service and which repository an HTTPS address names.
/// </summary>
/// <remarks>
/// The parser reads only the address text. It never contacts a service and reads no credential, so an address
/// it accepts can still name a repository that does not exist. It needs no composed reader:
/// <see cref="IWorkspaceHostedRepositoryDiscovery.ParseAddress"/> gives the same answers.
/// </remarks>
public static class HostedRepositoryAddressParser
{
    /// <summary>
    /// Reads the HTTPS address of a repository on github.com or on Azure DevOps Services.
    /// </summary>
    /// <param name="address">The address to read, or null when there is none.</param>
    /// <param name="parsed">
    /// The provider, the canonical address of its service and the locator of the repository: <c>owner/repository</c>
    /// on GitHub, without a <c>.git</c> suffix, and <c>project/repository</c>, decoded, on Azure DevOps. Null when
    /// the address is not accepted.
    /// </param>
    /// <returns>
    /// True for <c>https://github.com/{owner}/{repository}</c>,
    /// <c>https://dev.azure.com/{organization}/{project}/_git/{repository}</c> and
    /// <c>https://{organization}.visualstudio.com/{project}/_git/{repository}</c>. False for every other address: an
    /// SSH address, one of a self-hosted service, and one with credentials, a port of its own, a query, a fragment,
    /// a control character, a backslash, a dot segment, white space around it or a host that is read other than it
    /// is written, such as one with an invisible mark in it. False as well for a name the provider cannot hold: a
    /// GitHub repository that still ends in <c>.git</c> without its suffix, and an Azure DevOps project that begins
    /// with an underscore. False too for a doubled slash in the path, except at the end of a GitHub address.
    /// </returns>
    /// <remarks>
    /// Three forms that Azure DevOps itself uses are refused too: the clone address with a user name,
    /// <c>https://{organization}@dev.azure.com/{organization}/{project}/_git/{repository}</c>, the older address with
    /// a collection, <c>https://{organization}.visualstudio.com/DefaultCollection/{project}/_git/{repository}</c>, and
    /// the short address without a project, <c>https://dev.azure.com/{organization}/_git/{repository}</c>.
    /// </remarks>
    public static bool TryParse([NotNullWhen(true)] Uri? address, [NotNullWhen(true)] out HostedRepositoryAddress? parsed)
    {
        parsed = null;
        if (!HostedServiceAddress.IsCleanHttps(address) || !address.IsDefaultPort || !IsPlainText(address.OriginalString)
            || !IsHostAsWritten(address))
        {
            return false;
        }

        if (GitHubOrigin.TryParse(address.OriginalString, out GitHubOrigin? gitHub))
        {
            parsed = new("GitHub", new Uri("https://" + GitHubOrigin.Host + "/"), $"{gitHub.Owner}/{gitHub.Repository}");
        }
        else if (!HasEmptySegment(address.OriginalString)
            && AzureDevOpsOrigin.TryParse(address.OriginalString, out AzureDevOpsOrigin? ado)
            && AzureDevOpsOrigin.IsValidProject(ado.Project)
            && AzureDevOpsOrigin.IsValidSegment(ado.Repository)
            && HostedServiceAddress.Normalize("AzureDevOps", ado.OrganizationUrl) is { } service)
        {
            parsed = new("AzureDevOps", service, $"{ado.Project}/{ado.Repository}");
        }

        return parsed is not null;
    }

    /// <summary>
    /// Tells whether an address was written the way it is read. The original text still shows what a parsed address
    /// has resolved, trimmed or rewritten, and a query or a fragment that it was told not to take apart.
    /// </summary>
    /// <remarks>
    /// A control character and a query are refused by the checks of the parsed address as well. Both stay here on
    /// purpose, as a second line of defence.
    /// </remarks>
    private static bool IsPlainText(string text) =>
        !text.Any(character => char.IsControl(character) || character is '\\' or '?' or '#')
        && !char.IsWhiteSpace(text[0]) && !char.IsWhiteSpace(text[^1])
        && !text.Split('/').Any(segment => Uri.UnescapeDataString(segment) is "." or "..");

    /// <summary>
    /// Tells whether the host of an HTTPS address is written the way it is read. <see cref="Uri"/> drops a mark that
    /// shows nothing, such as one of the writing direction, so another host can look and read like a known one.
    /// </summary>
    private static bool IsHostAsWritten(Uri address)
    {
        string start = "https://" + address.Host;
        return address.OriginalString.StartsWith(start + "/", StringComparison.OrdinalIgnoreCase)
            || address.OriginalString.StartsWith(start + ":", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Tells whether an HTTPS address has two slashes in a row after the ones that follow its scheme. The origin of
    /// Azure DevOps drops an empty segment, so only the original text still shows it.
    /// </summary>
    private static bool HasEmptySegment(string text) =>
        text.LastIndexOf("//", StringComparison.Ordinal) > "https:".Length;
}
