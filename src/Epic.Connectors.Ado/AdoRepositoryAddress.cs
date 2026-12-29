using System.Diagnostics.CodeAnalysis;
using Epic.Connectors.Ado.Transport;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.Ado;

/// <summary>
/// Identifies one repository on Azure DevOps Services by its organization, project and name.
/// </summary>
/// <remarks>
/// An address exists only after <see cref="TryParse"/> accepted an origin, so credentials are used only for
/// origins on an Azure DevOps Services host with an unambiguous repository path. Instances are immutable and
/// safe to share between threads.
/// </remarks>
public sealed record AdoRepositoryAddress
{
    internal const string ProviderName = "ado";

    private const string ScpPrefix = "git@ssh." + AdoOrganizationUrl.CloudHost + ":v3/";
    private const string SshPrefix = "ssh://git@ssh." + AdoOrganizationUrl.CloudHost + "/v3/";
    private const string GitSegment = "_git";

    private AdoRepositoryAddress(AdoOrganizationUrl organization, string project, string repository)
    {
        Organization = organization;
        Project = project;
        Repository = repository;
    }

    /// <summary>
    /// Gets the address of the organization, in the host form and casing of the origin.
    /// </summary>
    /// <value>
    /// <c>https://dev.azure.com/{organization}</c> or <c>https://{organization}.visualstudio.com/</c>.
    /// </value>
    public Uri OrganizationUrl => Organization.Value;

    /// <summary>
    /// Gets the name of the project, decoded.
    /// </summary>
    /// <value>A non-empty name.</value>
    public string Project { get; }

    /// <summary>
    /// Gets the name of the repository, decoded.
    /// </summary>
    /// <value>A non-empty name.</value>
    public string Repository { get; }

    /// <summary>
    /// Gets the organization that may receive the access token for this repository.
    /// </summary>
    internal AdoOrganizationUrl Organization { get; }

    /// <summary>
    /// Resolves an approved organization endpoint to the canonical base URI for hosted API calls.
    /// </summary>
    public static Uri? NormalizeOrganizationEndpoint(Uri? address) => HostedServiceAddress.Normalize("AzureDevOps", address);

    /// <summary>
    /// Reads an Azure DevOps HTTPS or SSH clone URL without accepting lookalike hosts.
    /// </summary>
    /// <param name="origin">The Git origin of a checkout. May be <see langword="null"/> or empty.</param>
    /// <param name="address">The repository the origin names, or <see langword="null"/> when it is not accepted.</param>
    /// <returns>
    /// <see langword="true"/> for <c>https://dev.azure.com/{organization}/{project}/_git/{repository}</c>,
    /// <c>https://{organization}.visualstudio.com/{project}/_git/{repository}</c> and the two SSH forms of
    /// <c>ssh.dev.azure.com</c>; otherwise <see langword="false"/>.
    /// </returns>
    public static bool TryParse([NotNullWhen(true)] string? origin, [NotNullWhen(true)] out AdoRepositoryAddress? address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(origin))
        {
            return false;
        }

        // An SSH origin names the same path as HTTPS, without the "_git" segment.
        string? sshPath = origin.StartsWith(ScpPrefix, StringComparison.OrdinalIgnoreCase) ? origin[ScpPrefix.Length..]
            : origin.StartsWith(SshPrefix, StringComparison.OrdinalIgnoreCase) ? origin[SshPrefix.Length..]
            : null;
        string candidate = sshPath is null ? origin : "https://" + AdoOrganizationUrl.CloudHost + "/" + sshPath;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        string[] parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        if (uri.Host.Equals(AdoOrganizationUrl.CloudHost, StringComparison.OrdinalIgnoreCase))
        {
            if (sshPath is not null)
            {
                return parts.Length == 3 && TryCreate(AdoOrganizationUrl.CreateCloudAddress(parts[0]), parts[1], parts[2], out address);
            }

            return parts.Length == 4 && parts[2] == GitSegment
                && TryCreate(AdoOrganizationUrl.CreateCloudAddress(parts[0]), parts[1], parts[3], out address);
        }

        return sshPath is null
            && AdoOrganizationUrl.IsLegacyHost(uri.Host)
            && parts.Length == 3 && parts[1] == GitSegment
            && TryCreate("https://" + uri.Host, parts[0], parts[2], out address);
    }

    /// <summary>
    /// Refuses an unsupported origin before any settings or credential lookup.
    /// </summary>
    /// <exception cref="Epic.Reviews.Contracts.PullRequests.PullRequestAccessException">
    /// The origin names no repository on Azure DevOps Services.
    /// </exception>
    internal static AdoRepositoryAddress Require(string? origin) =>
        TryParse(origin, out AdoRepositoryAddress? address) ? address : throw AdoFailure.UnsupportedOrigin();

    private static bool TryCreate(string organizationAddress, string project, string repository, [NotNullWhen(true)] out AdoRepositoryAddress? address)
    {
        address = !string.IsNullOrWhiteSpace(project)
            && !string.IsNullOrWhiteSpace(repository)
            && Uri.TryCreate(organizationAddress, UriKind.Absolute, out Uri? url)
            && AdoOrganizationUrl.TryCreate(url, out AdoOrganizationUrl? organization)
                ? new AdoRepositoryAddress(organization, project, repository)
                : null;
        return address is not null;
    }
}
