namespace Epic.Designer.Requests;

/// <summary>
/// What a refusal of one request may say beyond the failure itself.
/// </summary>
/// <param name="ChecksVersion">True when the request type takes the version it read as <c>expectedVersion</c>.</param>
/// <param name="Current">The address of what exists, for a request that creates a thing that may exist already; otherwise <see langword="null"/>.</param>
/// <param name="StepField">The path of the field that names the step, for a request that names one; otherwise <see langword="null"/>.</param>
internal sealed record DesignerRefusalContext(bool ChecksVersion, IReadOnlyDictionary<string, string>? Current = null, string? StepField = null);
