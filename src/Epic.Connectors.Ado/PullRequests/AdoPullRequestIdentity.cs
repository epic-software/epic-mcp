using Epic.Connectors.Ado.Rest.Addresses;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Identifies one Azure DevOps pull request by its organization, the id of its repository and its number.
/// </summary>
/// <remarks>
/// An identity exists only after <see cref="Parse"/> accepted a locator, so the typed values never have to be
/// read from text again. Instances are immutable.
/// </remarks>
internal sealed record AdoPullRequestIdentity
{
    private AdoPullRequestIdentity(string organizationKey, Guid repositoryId, int number)
    {
        OrganizationKey = organizationKey;
        RepositoryId = repositoryId;
        Number = number;
        Locator = new PullRequestLocatorDto(
            new(AdoRepositoryAddress.ProviderName, organizationKey, repositoryId.ToString("D")),
            PullRequestLocatorDto.FormatNumber(number));
    }

    /// <summary>
    /// Gets the stored spelling of the organization the pull request belongs to.
    /// </summary>
    internal string OrganizationKey { get; }

    /// <summary>
    /// Gets the id Azure DevOps gave the repository. Never <see cref="Guid.Empty"/>.
    /// </summary>
    internal Guid RepositoryId { get; }

    /// <summary>
    /// Gets the number of the pull request. Always positive.
    /// </summary>
    internal int Number { get; }

    /// <summary>
    /// Gets the identity in its canonical text form, which is the one every answer and receipt carries.
    /// </summary>
    internal PullRequestLocatorDto Locator { get; }

    /// <summary>
    /// Reads a locator, accepting every spelling of the same organization, repository id and number.
    /// </summary>
    /// <param name="locator">The identity as Reviews holds it. May be <see langword="null"/>.</param>
    /// <returns>The typed identity.</returns>
    /// <exception cref="PullRequestAccessException">
    /// The locator belongs to another provider, or its organization, repository id or number cannot be read
    /// (<see cref="PullRequestFailureKind.Validation"/>).
    /// </exception>
    internal static AdoPullRequestIdentity Parse(PullRequestLocatorDto? locator)
    {
        if (locator?.Repository?.Provider != AdoRepositoryAddress.ProviderName
            || !locator.TryGetNumber(out int number)
            || !Guid.TryParse(locator.Repository.NativeRepositoryId, out Guid repositoryId)
            || repositoryId == Guid.Empty
            || !Uri.TryCreate(locator.Repository.Organization, UriKind.Absolute, out Uri? address)
            || !AdoOrganizationUrl.TryCreate(address, out AdoOrganizationUrl? organization))
        {
            throw new PullRequestAccessException(
                "Choose a valid Azure DevOps pull request.", PullRequestFailureKind.Validation);
        }

        return new AdoPullRequestIdentity(organization.Key, repositoryId, number);
    }
}
