using System.Text.Json.Serialization;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Keeps list responses small while allowing exact evidence on a detail read.
/// </summary>
public sealed record FindingResponse(string Id, string? OperationKey, string Title, string Description, DateTimeOffset RegisteredAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FindingDetailResponse? Detail = null);
