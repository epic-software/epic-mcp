using System.ComponentModel;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Contracts.Issues;

/// <summary>
/// Names an issue that its provider created, scoped to the repository it was created in.
/// </summary>
/// <param name="Repository">The repository the caller named and the provider confirmed.</param>
/// <param name="Number">The number people use for the issue within its repository. Always positive.</param>
/// <param name="IssueId">
/// The provider's own identity of the issue, opaque to callers. It stays the same when the issue moves to
/// another repository.
/// </param>
/// <param name="WebUrl">The page of the issue on the provider's own host.</param>
public sealed record IssueReferenceDto(
    [property: Description("The repository the issue was opened in.")] ProviderRepositoryDto Repository,
    [property: Description("Number of the issue in its repository.")] long Number,
    [property: Description("The provider's own ID of the issue.")] string IssueId,
    [property: Description("Address of the issue page at its provider.")] Uri WebUrl);
