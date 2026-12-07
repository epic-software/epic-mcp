using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Keeps list responses small while allowing exact evidence on a detail read.
/// </summary>
/// <param name="Id">Retained ID of the Finding.</param>
/// <param name="OperationKey">The operation key it was registered with, or null when it was registered without one.</param>
/// <param name="Title">Short title of the concern.</param>
/// <param name="Description">The concern and its consequence.</param>
/// <param name="RegisteredAt">When the Finding was registered, as an ISO 8601 time.</param>
/// <param name="Detail">Both evidence revisions, notes and pull request; absent in a search result.</param>
public sealed record FindingResponse(
    string Id,
    string? OperationKey,
    string Title,
    string Description,
    DateTimeOffset RegisteredAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FindingDetailResponse? Detail = null);
