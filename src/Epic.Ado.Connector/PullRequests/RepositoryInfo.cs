namespace Epic.Ado.Connector.PullRequests;

/// <summary>
/// Describes one Git repository of a project.
/// </summary>
/// <param name="Id">Repository id.</param>
/// <param name="Name">Repository name.</param>
/// <param name="DefaultBranch">Default branch without the refs/heads/ prefix, null for an empty repository.</param>
/// <param name="WebUrl">Browser link to the repository.</param>
public sealed record RepositoryInfo(Guid Id, string Name, string? DefaultBranch, Uri WebUrl);
