using System.Diagnostics.CodeAnalysis;

namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Stores one remote of a repository, with the provider endpoint it is hosted on when that is known.
/// </summary>
/// <remarks>This adapter reads remotes and never writes them. Registration records local checkouts only.</remarks>
[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
    Justification = "EF Core creates the row when it reads the table. Nothing in this adapter writes it.")]
internal sealed class RepositoryRemoteRow
{
    /// <summary>
    /// The repository the remote belongs to. Part of the key.
    /// </summary>
    public required Guid RepositoryId { get; init; }

    /// <summary>
    /// The position of the remote among the remotes of its repository, from zero. Part of the key.
    /// </summary>
    public required int Ordinal { get; init; }

    /// <summary>
    /// The organization that owns the repository and the provider endpoint.
    /// </summary>
    public required Guid OrganizationId { get; init; }

    /// <summary>
    /// The clone address of the remote.
    /// </summary>
    public required string CloneUrl { get; init; }

    /// <summary>
    /// The provider endpoint that hosts the remote, or null for a remote that is not hosted.
    /// </summary>
    public Guid? ConnectionId { get; init; }

    /// <summary>
    /// The address of the repository at its provider. Null exactly when the remote is not hosted.
    /// </summary>
    public string? RepositoryLocator { get; init; }

    /// <summary>
    /// The stored document with the provider's own identity of the repository, or null while it is unresolved.
    /// </summary>
    public string? ProviderIdentity { get; init; }
}
