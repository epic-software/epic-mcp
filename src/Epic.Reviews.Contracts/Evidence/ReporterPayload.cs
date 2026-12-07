using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains supplied reporter attribution independently of the Finding owner.
/// </summary>
/// <param name="DisplayName">Name of the person or tool that reported the concern.</param>
/// <param name="Initials">Short initials to show for the reporter; null when none.</param>
/// <param name="ExternalSubject">The reporter's identity in an outside system, such as an account name; null when none.</param>
public sealed record ReporterPayload(string DisplayName, string? Initials = null, string? ExternalSubject = null);
