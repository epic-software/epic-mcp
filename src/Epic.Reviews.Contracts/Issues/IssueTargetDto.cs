using System.Text.Json.Serialization;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Contracts.Issues;

/// <summary>
/// Says who can read what is written into a repository.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RepositoryVisibility>))]
public enum RepositoryVisibility
{
    /// <summary>
    /// Limits readers to the people who were given access to the repository.
    /// </summary>
    Private,
    /// <summary>
    /// Admits every member of the organization or enterprise that owns the repository.
    /// </summary>
    Internal,
    /// <summary>
    /// Admits everyone, signed in or not.
    /// </summary>
    Public
}

/// <summary>
/// Describes the repository an issue would be opened in, as its provider reports it at one moment.
/// </summary>
/// <param name="Repository">The stable identity that the provider confirmed.</param>
/// <param name="Visibility">Who can read an issue in this repository.</param>
/// <param name="AcceptsIssues">
/// <see langword="false"/> when issues are switched off or the repository is read-only.
/// </param>
/// <param name="WebUrl">The page of the repository on the provider's own host.</param>
public sealed record IssueTargetDto(ProviderRepositoryDto Repository, RepositoryVisibility Visibility, bool AcceptsIssues, Uri WebUrl);
