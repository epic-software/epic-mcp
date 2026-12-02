namespace Epic.Connectors.Ado.Settings;

/// <summary>
/// The names of the Azure DevOps settings as they are stored and as the settings page shows them.
/// </summary>
/// <remarks>
/// The first two names are persisted. Changing one orphans the stored value.
/// </remarks>
internal static class AdoSettingsFields
{
    internal const string OrganizationUrl = "azureDevOpsOrganizationUrl";
    internal const string CommentWritingStyle = "azureDevOpsCommentWritingStyle";

    /// <summary>
    /// A status the page shows and nothing stores: whether the host has an access token.
    /// </summary>
    internal const string TokenConfigured = "azureDevOpsPatConfigured";
}
