using System.Diagnostics.CodeAnalysis;
using Epic.Connectors.Ado.Rest.Addresses;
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
        address = AzureDevOpsOrigin.TryParse(origin, out AzureDevOpsOrigin? named)
            && AdoOrganizationUrl.TryCreate(named.OrganizationUrl, out AdoOrganizationUrl? organization)
                ? new(organization, named.Project, named.Repository)
                : null;
        return address is not null;
    }

    /// <summary>
    /// Refuses an unsupported origin before any settings or credential lookup.
    /// </summary>
    /// <exception cref="Epic.Reviews.Contracts.PullRequests.PullRequestAccessException">
    /// The origin names no repository on Azure DevOps Services.
    /// </exception>
    internal static AdoRepositoryAddress Require(string? origin) =>
        TryParse(origin, out AdoRepositoryAddress? address) ? address : throw AdoFailure.UnsupportedOrigin();
}
