namespace Epic.Configuration;

/// <summary>
/// Keeps installation preferences independent of provider credentials.
/// </summary>
public sealed class AzureDevOpsSettings
{
    /// <summary>
    /// Bounds the instruction text supplied when composing Azure DevOps comments.
    /// </summary>
    public const int MaximumCommentWritingStyleLength = 1000;

    /// <summary>
    /// Identifies the installation's single settings record.
    /// </summary>
    public int Id { get; } = 1;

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
    public AzureDevOpsSettings(Uri? azureDevOpsOrganizationUrl = null, string azureDevOpsCommentWritingStyle = "")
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
        if (organizationUrl is not null && (!organizationUrl.IsAbsoluteUri || organizationUrl.Scheme != Uri.UriSchemeHttps
            || organizationUrl.Host.Length == 0 || organizationUrl.UserInfo.Length != 0
            || organizationUrl.Query.Length != 0 || organizationUrl.Fragment.Length != 0))
            throw new ArgumentException("Use an absolute HTTPS organization URL without user information, query or fragment.", nameof(organizationUrl));
        ArgumentNullException.ThrowIfNull(commentWritingStyle);
        if (commentWritingStyle.Length > MaximumCommentWritingStyleLength)
            throw new ArgumentException("Comment writing style cannot exceed 1000 characters.", nameof(commentWritingStyle));
    }
}
