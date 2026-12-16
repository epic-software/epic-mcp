using Epic.Designer.Domain;

namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Keeps operation replay and ordering under the step requirement and source.
/// </summary>
internal sealed class UpdateRow
{
    /// <summary>
    /// The storage identity used by the baseline and code locations.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// The caller's update identity within the owning workspace.
    /// </summary>
    public required Guid RequestId { get; init; }

    /// <summary>
    /// The workspace that owns the update.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The step whose implementation was assessed.
    /// </summary>
    public required Guid StepId { get; init; }

    /// <summary>
    /// The requirement whose implementation was assessed.
    /// </summary>
    public required string RequirementId { get; init; }

    /// <summary>
    /// The Git repository source that was inspected.
    /// </summary>
    public required Guid GitRepositorySourceId { get; init; }

    /// <summary>
    /// The name of the Git reference that was inspected.
    /// </summary>
    public required string RefName { get; init; }

    /// <summary>
    /// The provider organization of the source as it was labelled at the time of the review.
    /// </summary>
    public required string ReviewedOrganization { get; init; }

    /// <summary>
    /// The repository locator of the source as it was labelled at the time of the review.
    /// </summary>
    public required string ReviewedLocator { get; init; }

    /// <summary>
    /// The repository name of the source as it was labelled at the time of the review.
    /// </summary>
    public required string ReviewedRepositoryName { get; init; }

    /// <summary>
    /// The wording of the requirement at the time of the review.
    /// </summary>
    public required string ReviewedRequirementDescription { get; init; }

    /// <summary>
    /// The description of the step at the time of the review.
    /// </summary>
    public required string ReviewedStepDescription { get; init; }

    /// <summary>
    /// The assessment. Stored as Implemented, Partial or NoImplementationFound.
    /// </summary>
    public required Assessment Assessment { get; init; }

    /// <summary>
    /// The summary of what the inspection found.
    /// </summary>
    public required string Summary { get; init; }

    /// <summary>
    /// The known gaps in the implementation, or null when none are recorded.
    /// </summary>
    public required string? Gaps { get; init; }

    /// <summary>
    /// The moment the update was recorded. Stored as UTC ticks.
    /// </summary>
    public required DateTimeOffset RecordedAtUtc { get; init; }

    /// <summary>
    /// The actor who recorded the update.
    /// </summary>
    public required string RecordedBy { get; init; }

    /// <summary>
    /// The order of the update among those of its step, requirement, source and reference, from
    /// one.
    /// </summary>
    public required int Sequence { get; init; }

    /// <summary>
    /// The hash of the recording request and its actor, which identifies a replay of the operation.
    /// </summary>
    public required string Fingerprint { get; init; }
}
