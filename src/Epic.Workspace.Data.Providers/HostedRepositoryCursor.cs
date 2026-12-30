using System.Globalization;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Writes and reads the cursors of the paged repository listing.
/// </summary>
/// <remarks>
/// A cursor is text of a caller. It is admitted only when it is, character for character, a cursor this class
/// writes. That bounds its length, and no other text of a caller gets near a route.
/// </remarks>
internal static class HostedRepositoryCursor
{
    private const string InstallationPage = "installation:";
    private const string UserPage = "user:";
    private const string AfterRepository = "after:";

    /// <summary>
    /// Names a page of one of the two GitHub routes that list repositories.
    /// </summary>
    internal static string GitHubPage(bool ofInstallation, int page) =>
        (ofInstallation ? InstallationPage : UserPage) + page.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads the route and the page of a GitHub cursor.
    /// </summary>
    /// <param name="cursor">The text the caller passed.</param>
    /// <param name="maximumPage">The last page the reader follows.</param>
    /// <exception cref="WorkspaceProviderException">The text names no page from the second to the last one.</exception>
    internal static (bool OfInstallation, int Page) ReadGitHubPage(string cursor, int maximumPage)
    {
        bool ofInstallation = cursor.StartsWith(InstallationPage, StringComparison.Ordinal);
        string number = cursor[(cursor.IndexOf(':', StringComparison.Ordinal) + 1)..];
        return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int page) && page > 1 && page <= maximumPage
            && cursor == GitHubPage(ofInstallation, page) ? (ofInstallation, page) : throw Unknown();
    }

    /// <summary>
    /// Names the position after an Azure DevOps repository.
    /// </summary>
    /// <param name="repositoryId">The native ID of the last repository of a page.</param>
    internal static string After(string repositoryId) => AfterRepository + repositoryId;

    /// <summary>
    /// Reads the native ID of the repository an Azure DevOps page starts after.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">The text names no repository ID in its native form.</exception>
    internal static string ReadAfter(string cursor)
    {
        string? id = HostedGitJson.GuidId(cursor[(cursor.IndexOf(':', StringComparison.Ordinal) + 1)..]);
        return id is not null && cursor == After(id) ? id : throw Unknown();
    }

    private static WorkspaceProviderException Unknown() =>
        WorkspaceProviderException.Invalid("Use the cursor of the previous page of this connection, or none for the first page.");
}
