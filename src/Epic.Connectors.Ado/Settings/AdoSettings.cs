namespace Epic.Connectors.Ado.Settings;

/// <summary>
/// Keeps installation preferences independent of provider credentials.
/// </summary>
public sealed class AdoSettings
{
    /// <summary>
    /// Bounds the instruction text supplied when composing Azure DevOps comments.
    /// </summary>
    public const int MaximumCommentWritingStyleLength = 1000;

    /// <summary>
    /// Selects the organization independently of the environment's access token.
    /// </summary>
    public Uri? AzureDevOpsOrganizationUrl { get; private set; }

    /// <summary>
    /// Preserves the user's comment instructions, including paragraph breaks.
    /// </summary>
    public string AzureDevOpsCommentWritingStyle { get; private set; }

    /// <summary>
    /// Allows a fresh installation to remain unconfigured until an organization is selected.
    /// </summary>
    public AdoSettings(Uri? azureDevOpsOrganizationUrl = null, string azureDevOpsCommentWritingStyle = "")
    {
        Validate(azureDevOpsOrganizationUrl, azureDevOpsCommentWritingStyle);
        AzureDevOpsOrganizationUrl = azureDevOpsOrganizationUrl;
        AzureDevOpsCommentWritingStyle = azureDevOpsCommentWritingStyle;
    }

    /// <summary>
    /// Admits both preferences before replacing either one.
    /// </summary>
    public void ConfigureAzureDevOps(Uri? organizationUrl, string commentWritingStyle)
    {
        Validate(organizationUrl, commentWritingStyle);
        AzureDevOpsOrganizationUrl = organizationUrl;
        AzureDevOpsCommentWritingStyle = commentWritingStyle;
    }

    private static void Validate(Uri? organizationUrl, string commentWritingStyle)
    {
        if (organizationUrl is not null && !AdoOrganizationUrl.TryCreate(organizationUrl, out _))
        {
            throw new ArgumentException("Use https://dev.azure.com/{organization} or https://{organization}.visualstudio.com.", nameof(organizationUrl));
        }

        ArgumentNullException.ThrowIfNull(commentWritingStyle);
        if (commentWritingStyle.Length > MaximumCommentWritingStyleLength)
        {
            throw new ArgumentException("Comment writing style cannot exceed 1000 characters.", nameof(commentWritingStyle));
        }
    }
}
