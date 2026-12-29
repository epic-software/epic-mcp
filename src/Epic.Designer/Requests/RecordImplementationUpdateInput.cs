using Epic.Designer.Contracts;

namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that records a complete assessment. The target names the scenario and the request ID is the
/// ID of the assessment.
/// </summary>
/// <remarks>
/// The input carries three things that were read: the wording of the step, the wording of the requirement and the
/// latest assessment. So it states them by name in place of one <c>expectedVersion</c>.
/// </remarks>
/// <param name="StepId">ID of an active step in a flow of the scenario (a UUID).</param>
/// <param name="RequirementId">ID of a requirement linked to the step.</param>
/// <param name="SourceId">ID of the registered Git source (a UUID).</param>
/// <param name="RefName">Fully qualified branch.</param>
/// <param name="ScannedHeadCommit">Full commit ID of the branch head that was read.</param>
/// <param name="ScannedAtUtc">When the head was read.</param>
/// <param name="ExpectedRequirementVersion">Wording version of the requirement as read.</param>
/// <param name="ExpectedStepVersion">Wording version of the step as read.</param>
/// <param name="Assessment">Implemented, Partial or NoImplementationFound.</param>
/// <param name="Summary">What was found.</param>
/// <param name="Locations">The code that supports the assessment.</param>
/// <param name="ExpectedLatestUpdateId">ID of the latest assessment as read; left out when there was none.</param>
/// <param name="Gaps">What is still missing; required for Partial.</param>
public sealed record RecordImplementationUpdateInput(string StepId, string RequirementId, string SourceId, string RefName, string ScannedHeadCommit,
    string ScannedAtUtc, string ExpectedRequirementVersion, string ExpectedStepVersion, ImplementationAssessment Assessment, string Summary,
    RecordedCodeInput[] Locations, string? ExpectedLatestUpdateId = null, string? Gaps = null);
