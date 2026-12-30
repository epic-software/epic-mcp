namespace Epic.Workspace.Contracts;

/// <summary>
/// Names one branch of a hosted repository and the commit at its head.
/// </summary>
/// <param name="RefName">The fully qualified branch, such as <c>refs/heads/main</c>.</param>
/// <param name="Commit">The full ID of the head commit, in lowercase.</param>
public sealed record HostedBranch(string RefName, string Commit);
