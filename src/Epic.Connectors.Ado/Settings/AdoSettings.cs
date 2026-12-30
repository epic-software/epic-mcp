using System.Globalization;
using Epic.Connectors.Ado.Rest.Addresses;

namespace Epic.Connectors.Ado.Settings;

/// <summary>
/// The Azure DevOps preferences of one installation: which organization to use and how to write comments.
/// </summary>
/// <remarks>
/// The access token is not part of the settings; the host supplies it. An instance is validated when it is
/// created and cannot change afterwards, so it is safe to share between threads.
/// </remarks>
public sealed record AdoSettings
{
    /// <summary>
    /// The largest number of characters a comment writing style may have.
    /// </summary>
    public const int MaximumCommentWritingStyleLength = 1000;

    /// <summary>
    /// Creates the settings. Without arguments they describe an installation that is not configured yet.
    /// </summary>
    /// <param name="organizationUrl">
    /// The organization, as <c>https://dev.azure.com/{organization}</c> or
    /// <c>https://{organization}.visualstudio.com</c>, or <see langword="null"/> when none is chosen.
    /// </param>
    /// <param name="commentWritingStyle">
    /// The instructions for writing comments, at most <see cref="MaximumCommentWritingStyleLength"/>
    /// characters. Empty when there are none.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="organizationUrl"/> is no Azure DevOps Services organization address, or
    /// <paramref name="commentWritingStyle"/> is too long.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="commentWritingStyle"/> is <see langword="null"/>.</exception>
    public AdoSettings(Uri? organizationUrl = null, string commentWritingStyle = "")
    {
        if (organizationUrl is not null && !AdoOrganizationUrl.TryCreate(organizationUrl, out _))
        {
            throw new ArgumentException(
                "Use https://dev.azure.com/{organization} or https://{organization}.visualstudio.com.", nameof(organizationUrl));
        }

        ArgumentNullException.ThrowIfNull(commentWritingStyle);
        if (commentWritingStyle.Length > MaximumCommentWritingStyleLength)
        {
            throw new ArgumentException(
                string.Create(CultureInfo.InvariantCulture, $"Comment writing style cannot exceed {MaximumCommentWritingStyleLength} characters."),
                nameof(commentWritingStyle));
        }

        OrganizationUrl = organizationUrl;
        CommentWritingStyle = commentWritingStyle;
    }

    /// <summary>
    /// Gets the organization that may receive the access token.
    /// </summary>
    /// <value>The address as it was given, or <see langword="null"/> when none is chosen.</value>
    public Uri? OrganizationUrl { get; }

    /// <summary>
    /// Gets the instructions for writing comments, with their line breaks as authored.
    /// </summary>
    /// <value>Never <see langword="null"/>. Empty when there are none.</value>
    public string CommentWritingStyle { get; }
}
