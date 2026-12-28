namespace Epic.Workspace.Contracts;

/// <summary>
/// Names what a provider request does, so a credential source can issue a credential that permits that and
/// nothing more.
/// </summary>
/// <remarks>
/// The words are those of Epic and not of a provider. A source that issues narrowed credentials maps each
/// kind to the permissions of its provider; a source with one configured token ignores the kind.
/// </remarks>
public enum ProviderAccessKind
{
    /// <summary>
    /// Reads which repositories exist and who they are: listing candidates and resolving a repository identity.
    /// </summary>
    Discover,

    /// <summary>
    /// Reads code: branches, commits, trees and files.
    /// </summary>
    Code,

    /// <summary>
    /// Reads pipeline runs.
    /// </summary>
    Runs,

    /// <summary>
    /// Reads pull requests with their commits, files, reviews, checks and branch rules.
    /// </summary>
    Reviews,

    /// <summary>
    /// Writes a pull request comment: posts, answers, edits or deletes one.
    /// </summary>
    Comment,

    /// <summary>
    /// Opens an issue.
    /// </summary>
    Issue,

    /// <summary>
    /// Reads work items.
    /// </summary>
    WorkItems
}

/// <summary>
/// Asks for the credential of one read through a provider connection of a workspace.
/// </summary>
/// <remarks>
/// Two requests are equal when they name the same connection, the same access and the same repository IDs in
/// the same order.
/// </remarks>
/// <param name="Connection">The provider connection of a workspace that the read goes through.</param>
/// <param name="Access">What the read does at the provider.</param>
/// <param name="NativeRepositoryIds">
/// The provider's own IDs of the repositories the read is for, as <see cref="ProviderRepositoryDto"/> carries
/// them. Empty when the read is not bound to a repository it already knows: listing candidates, or resolving
/// a repository by its name.
/// </param>
public sealed record ProviderCredentialRequest(
    WorkspaceProviderConnection Connection,
    ProviderAccessKind Access,
    IReadOnlyList<string> NativeRepositoryIds)
{
    /// <summary>
    /// Compares the repository IDs one by one, so two requests for the same read are the same request.
    /// </summary>
    /// <param name="other">The request to compare with, or <see langword="null"/>.</param>
    /// <returns>
    /// <see langword="true"/> when connection, access and repository IDs are equal; otherwise
    /// <see langword="false"/>.
    /// </returns>
    public bool Equals(ProviderCredentialRequest? other) =>
        other is not null && Connection == other.Connection && Access == other.Access
        && NativeRepositoryIds.SequenceEqual(other.NativeRepositoryIds, StringComparer.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Connection);
        hash.Add(Access);
        foreach (string id in NativeRepositoryIds)
        {
            hash.Add(id, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }
}

/// <summary>
/// Asks for the credential of one review call, which knows its repository by the origin of a checkout and
/// not by a provider connection.
/// </summary>
/// <param name="Provider">The provider as a credential names it: "GitHub" or "AzureDevOps".</param>
/// <param name="Origin">
/// The address of the repository at the provider, in one spelling whatever the checkout wrote: HTTPS, lower
/// case, without credentials, query or <c>.git</c> suffix, as in <c>https://github.com/owner/repository</c>.
/// A call that discovers the repositories of an account carries the address of that account, as in
/// <c>https://github.com/owner</c>.
/// </param>
/// <param name="Access">What the call does at the provider.</param>
public sealed record ProviderOriginCredentialRequest(string Provider, Uri Origin, ProviderAccessKind Access);
