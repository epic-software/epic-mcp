using System.ComponentModel;
using System.Text.Json.Serialization;
using Epic.Reviews.Contracts.Issues;

namespace Epic.Reviews.Contracts;

/// <summary>
/// Binds the intent to open an issue to one Finding revision, one retry identity and the audience its author accepted.
/// </summary>
/// <param name="WorkspaceId">The workspace whose registered repositories define the scope.</param>
/// <param name="FindingId">The retained Finding identity.</param>
/// <param name="RevisionId">The revision whose evidence the issue describes: the current or the initial one.</param>
/// <param name="OperationKey">The caller-owned replay identity of this issue.</param>
/// <param name="Title">The exact title: one line, at most 256 characters.</param>
/// <param name="Body">The exact text, at most 65536 characters.</param>
/// <param name="ConfirmedVisibility">The visibility of the repository as it was shown to the author.</param>
public sealed record OpenFindingIssue(Guid WorkspaceId, string FindingId, string RevisionId, Guid OperationKey,
    string Title, string Body, RepositoryVisibility ConfirmedVisibility);

/// <summary>
/// Separates an acknowledged issue from a rejection and from a write whose outcome cannot be proved.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FindingIssueStatus>))]
public enum FindingIssueStatus
{
    /// <summary>
    /// Prevents another dispatch after response loss or an interrupted publisher.
    /// </summary>
    Uncertain,
    /// <summary>
    /// Allows an explicit retry after a known rejection without a provider side effect.
    /// </summary>
    Rejected,
    /// <summary>
    /// Requires a validated provider issue reference.
    /// </summary>
    Opened
}

/// <summary>
/// Retains the exact published title and text, and the issue the provider created for them.
/// </summary>
/// <param name="OperationKey">The replay identity of the attempt.</param>
/// <param name="FindingId">The Finding the issue belongs to.</param>
/// <param name="RevisionId">The revision the issue describes.</param>
/// <param name="Title">The title as it was sent.</param>
/// <param name="Body">The text as it was sent.</param>
/// <param name="ConfirmedVisibility">The visibility the author accepted.</param>
/// <param name="Status">The latest known outcome.</param>
/// <param name="Issue">The created issue; <see langword="null"/> unless the status is <see cref="FindingIssueStatus.Opened"/>.</param>
/// <param name="Message">What the author should know about a rejected or uncertain attempt; otherwise <see langword="null"/>.</param>
/// <param name="OpenedAt">When the provider acknowledged the issue; otherwise <see langword="null"/>.</param>
/// <param name="RepositoryUrl">The provider-verified repository link retained before dispatch, or null on older attempts.</param>
public sealed record FindingIssueReceipt(
    [property: Description("The operation key of the attempt.")] Guid OperationKey,
    [property: Description("Retained ID of the Finding.")] string FindingId,
    [property: Description("ID of the evidence revision the issue describes.")] string RevisionId,
    [property: Description("The title as it was sent.")] string Title,
    [property: Description("The text as it was sent.")] string Body,
    [property: Description("The repository visibility the person accepted.")] RepositoryVisibility ConfirmedVisibility,
    [property: Description("Opened once the provider acknowledged the issue, Rejected when it refused it, Uncertain when the outcome is unknown and must be checked at the provider.")] FindingIssueStatus Status,
    [property: Description("The created issue; null unless the status is Opened.")] IssueReferenceDto? Issue,
    [property: Description("What to know about a rejected or uncertain attempt; otherwise null.")] string? Message,
    [property: Description("When the provider acknowledged the issue, as an ISO 8601 time; otherwise null.")] DateTimeOffset? OpenedAt,
    [property: Description("Address of the provider-verified repository, or null on older attempts.")] Uri? RepositoryUrl = null);

/// <summary>
/// Tells the author where the issue of a Finding would be opened and who could read it there.
/// </summary>
/// <param name="RepositoryName">The name of the repository in the workspace.</param>
/// <param name="WebUrl">The page of the repository on the provider's own host.</param>
/// <param name="Visibility">Who can read an issue in this repository. The author confirms exactly this value.</param>
/// <param name="AcceptsIssues"><see langword="false"/> when issues are switched off or the repository is read-only.</param>
public sealed record FindingIssueTarget(
    [property: Description("Name of the repository in the workspace.")] string RepositoryName,
    [property: Description("Address of the repository at its provider.")] Uri WebUrl,
    [property: Description("Who can read an issue in this repository: Private, Internal or Public. Pass it as confirmedVisibility once the person accepts it.")] RepositoryVisibility Visibility,
    [property: Description("False when issues are switched off or the repository is read-only.")] bool AcceptsIssues);

/// <summary>
/// Lets the app open an issue for a Finding without selecting provider APIs or supplying repository authority.
/// </summary>
public interface IFindingIssueService
{
    /// <summary>
    /// Reads the repository of a Finding from its provider, so the author can see the audience before deciding.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define the scope.</param>
    /// <param name="findingId">The retained Finding identity.</param>
    /// <param name="cancellationToken">Cancels admission and the provider read.</param>
    /// <returns>The repository as its provider describes it at this moment.</returns>
    /// <exception cref="ReviewValidationException">
    /// A required field is absent, the repository is not registered in the workspace, or it has no single
    /// resolved provider identity.
    /// </exception>
    /// <exception cref="ReviewNotFoundException">The Finding does not exist in the selected workspace.</exception>
    /// <exception cref="ReviewStorageException">The Finding cannot be read.</exception>
    /// <exception cref="PullRequests.PullRequestAccessException">
    /// The provider cannot open issues, refuses the read, cannot be reached, or names another repository.
    /// </exception>
    Task<FindingIssueTarget> GetTargetAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken);

    /// <summary>
    /// Opens one issue per operation key and never redispatches an uncertain operation.
    /// </summary>
    /// <param name="command">The workspace, Finding revision, exact title and text, and the confirmed visibility.</param>
    /// <param name="cancellationToken">Cancels admission and provider access; cancellation cannot undo an external write.</param>
    /// <returns>A durable provider receipt, a known rejection, or an outcome that needs a look at the provider.</returns>
    /// <exception cref="ArgumentNullException">The command is null.</exception>
    /// <exception cref="ReviewValidationException">
    /// A required field is absent, the title or the text is too long, the title is not one line, the repository
    /// is not registered in the workspace, or it has no single resolved provider identity.
    /// </exception>
    /// <exception cref="ReviewNotFoundException">The Finding does not exist in the selected workspace.</exception>
    /// <exception cref="ReviewConflictException">
    /// The selected revision is no longer one of the Finding's revisions, the operation key already belongs to
    /// a different issue, or the Finding already has an opened issue.
    /// </exception>
    /// <exception cref="ReviewStorageException">The publication record cannot be read or written.</exception>
    Task<FindingIssueReceipt> OpenAsync(OpenFindingIssue command, CancellationToken cancellationToken);
}
