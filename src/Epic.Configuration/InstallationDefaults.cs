namespace Epic.Configuration;

/// <summary>
/// Keeps module operations within the same installation's registered repository catalog.
/// </summary>
public static class InstallationDefaults
{
    /// <summary>
    /// Preserves persisted catalog scope when independently loaded modules resolve membership.
    /// </summary>
    public static readonly Guid OrganizationId = new("99b7162e-af26-46ca-90bf-1c4b4363538a");
}
