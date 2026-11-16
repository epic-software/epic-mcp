namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains supplied reporter attribution independently of the Finding owner.
/// </summary>
public sealed record ReporterPayload(string DisplayName, string? Initials = null, string? ExternalSubject = null);
