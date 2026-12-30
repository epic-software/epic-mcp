namespace Epic.Workspace.Contracts;

/// <summary>
/// Holds one page of the repositories a connection can discover.
/// </summary>
/// <remarks>
/// A walk whose pages repeat a repository across pages can end without a failure while it holds fewer repositories than
/// exist, because one page cannot see another. A caller that needs the whole list or a failure uses
/// <see cref="IWorkspaceHostedRepositoryDiscovery.ListAsync"/>.
/// </remarks>
/// <param name="Repositories">
/// The repositories of this page, at most 100 and each once. A page can be empty and still have a next one.
/// </param>
/// <param name="NextCursor">
/// The cursor that reads the next page of the same connection, or null on the last page. Pass it back unchanged:
/// its text has no meaning to a caller. It holds no credential and no address.
/// </param>
public sealed record HostedRepositoryPage(ResolvedHostedRepository[] Repositories, string? NextCursor);
