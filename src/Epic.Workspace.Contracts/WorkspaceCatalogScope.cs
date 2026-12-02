namespace Epic.Workspace.Contracts;

/// <summary>
/// Keeps independently loaded catalog consumers within the same installation scope.
/// </summary>
public static class WorkspaceCatalogScope
{
    /// <summary>
    /// Preserves the organization identity used by existing catalog registrations.
    /// </summary>
    public static readonly Guid OrganizationId = new("99b7162e-af26-46ca-90bf-1c4b4363538a");
}
