using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains supplied reporter attribution independently of the Finding owner.
/// </summary>
public sealed record ReporterPayload(
    [property: Description("Name of the person or tool that reported the concern.")] string DisplayName,
    [property: Description("Short initials to show for the reporter; null when none.")] string? Initials = null,
    [property: Description("The reporter's identity in an outside system, such as an account name; null when none.")] string? ExternalSubject = null);
