using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Keeps list responses small while allowing exact evidence on a detail read.
/// </summary>
public sealed record FindingResponse(
    [property: Description("Retained ID of the Finding. Pass it as id to reviews_finding_get.")] string Id,
    [property: Description("The operation key it was registered with, or null when it was not registered through reviews_finding_register.")] string? OperationKey,
    [property: Description("Short title of the concern.")] string Title,
    [property: Description("The concern and its consequence.")] string Description,
    [property: Description("When the Finding was registered, as an ISO 8601 time.")] DateTimeOffset RegisteredAt,
    [property: Description("Both evidence revisions, notes and pull request; absent in a search result.")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FindingDetailResponse? Detail = null);
