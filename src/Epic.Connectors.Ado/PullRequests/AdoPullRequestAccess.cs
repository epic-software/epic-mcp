using System.Globalization;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Keeps origin and credential checks identical for PR observations and comment commands.
/// </summary>
internal sealed class AdoPullRequestAccess(Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization, Func<string?> readToken)
{
    internal async ValueTask<AdoRepositoryAddress> AddressAsync(string origin, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var address = AdoRepositoryAddress.Parse(origin) ?? throw new PullRequestAccessException("This checkout needs an Azure DevOps origin remote.", PullRequestFailureKind.Validation);
        var organization = await readConfiguredOrganization(token);
        if (organization is not null && AdoRepositoryAddress.OrganizationKey(organization) != AdoRepositoryAddress.OrganizationKey(address.OrganizationUrl))
            throw new PullRequestAccessException("The checkout's Azure DevOps organization differs from Settings.", PullRequestFailureKind.Validation);
        return address;
    }

    internal AdoConnection Open(AdoRepositoryAddress address)
    {
        var secret = readToken();
        if (string.IsNullOrWhiteSpace(secret)) throw new PullRequestAccessException("Set EPIC_ADO_PAT on the Epic host with Azure DevOps code access.", PullRequestFailureKind.MissingCredentials);
        return new(address.OrganizationUrl, secret);
    }

    internal static int Number(PullRequestLocatorDto identity, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        const string prefix = "number:";
        if (identity?.Repository?.Provider != "ado" || !identity.Reference.StartsWith(prefix, StringComparison.Ordinal) ||
            !int.TryParse(identity.Reference.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0 ||
            !Guid.TryParse(identity.Repository.NativeRepositoryId, out var repository) || repository == Guid.Empty)
            throw new PullRequestAccessException("Choose a valid Azure DevOps pull request.", PullRequestFailureKind.Validation);
        return number;
    }

    internal static void MatchOrganization(AdoRepositoryAddress address, PullRequestLocatorDto identity)
    {
        if (identity.Repository.Organization != AdoRepositoryAddress.OrganizationKey(address.OrganizationUrl))
            throw new PullRequestAccessException("The selected repository belongs to another organization.", PullRequestFailureKind.IdentityMismatch);
    }
}
