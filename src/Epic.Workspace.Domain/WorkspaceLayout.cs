using System.Buffers;
using System.Text;

namespace Epic.Workspace.Domain;

/// <summary>
/// Composes every path Epic manages inside one workspace folder.
/// </summary>
/// <remarks>
/// A layout exists only for a folder that passed the folder rule, and every name joined below it is
/// one portable directory segment, so a composed path never leaves the folder. The rule reads only the
/// path text and never touches the filesystem, as <see cref="CheckoutLocation"/> does. A stored folder
/// is judged again when it is read, because the database file may come from somewhere other than this
/// installation.
/// </remarks>
public sealed record WorkspaceLayout
{
    /// <summary>
    /// The longest workspace folder, in UTF-16 characters after normalization.
    /// </summary>
    /// <remarks>
    /// A checkout name and a worktree name follow the folder in every managed path, and tools other
    /// than Epic's own Git may stop at 260 characters on Windows.
    /// </remarks>
    public const int MaxFolderLength = 150;

    // A slug of this length still passes the directory name rule after the fallback prefix is added.
    private const int MaxWorktreeNameLength = 80;

    // Past the drive root, Windows reads a colon as a stream name and never accepts the other characters in a folder name.
    private static readonly SearchValues<char> s_forbiddenOnWindows = SearchValues.Create(":\"<>|?*");

    private const string FolderRule = "Use the full path of a local folder below a drive or filesystem root, of at most 150 characters.";

    private WorkspaceLayout(string folder) => Folder = folder;

    /// <summary>
    /// The workspace folder: fully qualified, normalized and without a trailing separator.
    /// </summary>
    public string Folder { get; }

    /// <summary>
    /// Admits a folder a user chose for a workspace.
    /// </summary>
    /// <param name="folder">The typed folder.</param>
    /// <returns>The layout of the normalized folder.</returns>
    /// <exception cref="WorkspaceRuleException">The text is not a workspace folder by the rule of <see cref="TryCreate"/>.</exception>
    public static WorkspaceLayout Create(string folder) => TryCreate(folder) ?? throw new WorkspaceRuleException(FolderRule, nameof(folder));

    /// <summary>
    /// Judges a typed or stored folder without throwing, so a read can publish nothing for a folder that fails.
    /// </summary>
    /// <param name="folder">The typed or stored folder. Null and blank are not folders.</param>
    /// <returns>
    /// The layout, or null when the text is not fully qualified, names a UNC, WebDAV or device
    /// location, is a filesystem root, holds a control character or a character Windows forbids in a
    /// folder name, or is longer than <see cref="MaxFolderLength"/> characters after normalization.
    /// </returns>
    /// <remarks>
    /// Normalization resolves "." and ".." segments and separators from the text alone. A drive letter
    /// mapped to a network share is accepted, because the user created that mapping.
    /// </remarks>
    public static WorkspaceLayout? TryCreate(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || folder.Any(char.IsControl)
            || !Path.IsPathFullyQualified(folder) || !CheckoutLocation.IsLocal(folder))
        {
            return null;
        }

        // IsLocal normalized this text already, so normalization cannot throw here.
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        bool isRoot = Path.GetDirectoryName(full) is null;
        return isRoot || full.Length > MaxFolderLength || HasForbiddenCharacter(full) ? null : new WorkspaceLayout(full);
    }

    /// <summary>
    /// The folder that holds the main checkout of every linked repository.
    /// </summary>
    public string ReposPath() => Path.Join(Folder, "repos");

    /// <summary>
    /// The folder that holds the extra working trees, grouped by checkout name.
    /// </summary>
    public string WorktreesPath() => Path.Join(Folder, "worktrees");

    /// <summary>
    /// The path of a repository's main checkout: <c>repos/&lt;checkout name&gt;</c>.
    /// </summary>
    /// <param name="checkoutName">The checkout name the workspace reserved for the repository.</param>
    /// <exception cref="WorkspaceRuleException">The name is not one portable directory segment by <see cref="IsDirectoryName"/>.</exception>
    public string MainCheckoutPath(string checkoutName) => Path.Join(ReposPath(), Segment(checkoutName, nameof(checkoutName)));

    /// <summary>
    /// The folder a clone is made in before it is published under its checkout name: <c>repos/.epic-clone-&lt;operation id&gt;</c>.
    /// </summary>
    /// <param name="operationId">The checkout operation that owns the clone.</param>
    /// <remarks>
    /// The name starts with a period, so a synchronization skips the folder. It names its operation, so
    /// what an interrupted clone left behind can be found and removed.
    /// </remarks>
    public string CloneStagingPath(Guid operationId) => Path.Join(ReposPath(), $".epic-clone-{operationId:N}");

    /// <summary>
    /// The path of one extra working tree: <c>worktrees/&lt;checkout name&gt;/&lt;worktree name&gt;</c>.
    /// </summary>
    /// <param name="checkoutName">The checkout name the workspace reserved for the repository.</param>
    /// <param name="worktreeName">A name made by <see cref="WorktreeName"/> or reported by Git for this repository.</param>
    /// <exception cref="WorkspaceRuleException">A name is not one portable directory segment by <see cref="IsDirectoryName"/>.</exception>
    public string WorktreePath(string checkoutName, string worktreeName) =>
        Path.Join(WorktreesPath(), Segment(checkoutName, nameof(checkoutName)), Segment(worktreeName, nameof(worktreeName)));

    /// <summary>
    /// Tells whether two workspace folders are the same folder or lie inside one another.
    /// </summary>
    /// <param name="other">The layout of another workspace.</param>
    /// <returns>True when the folders are equal, or one is an ancestor of the other.</returns>
    /// <exception cref="ArgumentNullException">The other layout is null.</exception>
    /// <remarks>
    /// Two workspaces that share any part of a folder would each see the other's clones as their own.
    /// The comparison reads the normalized text with the host's case rule: letter case is ignored on
    /// Windows and significant elsewhere. A link or a mapped drive that leads two different texts to
    /// one folder is not seen.
    /// </remarks>
    public bool Overlaps(WorkspaceLayout other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Holds(Folder, other.Folder) || Holds(other.Folder, Folder);
    }

    /// <summary>
    /// Decides whether a stored or reported name may be joined below the workspace folder.
    /// </summary>
    /// <param name="name">A checkout name or a worktree name. Null and blank are not names.</param>
    /// <returns>True for one portable directory segment of at most 100 characters; false for everything that could leave its parent folder or that a supported filesystem refuses.</returns>
    public static bool IsDirectoryName(string? name) => WorkspaceGuard.IsDirectoryName(name);

    /// <summary>
    /// Keeps managed checkout names out of the namespace reserved for private staging directories.
    /// </summary>
    public static bool IsManagedCheckoutName(string? name) => name is { Length: > 0 } && name[0] != '.' && IsDirectoryName(name);

    /// <summary>
    /// Turns a branch name into the directory name of its working tree, so no typed text is ever joined into a path.
    /// </summary>
    /// <param name="branchName">A branch name such as <c>feature/login</c>.</param>
    /// <returns>
    /// The name with every run of characters other than ASCII letters, digits, period, underscore and
    /// hyphen replaced by one hyphen, without leading or trailing hyphens and periods, and cut to 80
    /// characters: <c>feature-login</c>. A result that is empty or a Windows device name gets the
    /// prefix <c>branch</c>. Two branches can share a name; the caller numbers the second one.
    /// </returns>
    /// <exception cref="WorkspaceRuleException">The branch name is null or blank.</exception>
    public static string WorktreeName(string branchName)
    {
        WorkspaceGuard.Text(branchName, "A branch name is required.", nameof(branchName));
        var name = new StringBuilder(branchName.Length);
        foreach (char c in branchName)
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '.' or '_')
            {
                name.Append(c);
            }
            else if (name.Length > 0 && name[^1] != '-')
            {
                name.Append('-');
            }
        }

        string slug = name.ToString().Trim('-', '.');
        if (slug.Length > MaxWorktreeNameLength)
        {
            slug = slug[..MaxWorktreeNameLength].TrimEnd('-', '.');
        }

        return WorkspaceGuard.IsDirectoryName(slug) ? slug : $"branch-{slug}".TrimEnd('-');
    }

    /// <summary>
    /// The host's rule for comparing folder names and paths: letter case is ignored on Windows and significant elsewhere.
    /// </summary>
    public static StringComparison NameComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    // True when the inner folder is the outer folder or lies below it. A longer sibling name is not below it.
    private static bool Holds(string outer, string inner) =>
        inner.StartsWith(outer, NameComparison)
        && (inner.Length == outer.Length || inner[outer.Length] == Path.DirectorySeparatorChar);

    private static string Segment(string name, string parameter) => WorkspaceGuard.IsDirectoryName(name)
        ? name
        : throw new WorkspaceRuleException("Use one portable directory name of 1 through 100 characters.", parameter);

    // A drive root is three characters. Elsewhere than on Windows all of these characters are ordinary.
    private static bool HasForbiddenCharacter(string full) =>
        OperatingSystem.IsWindows() && full.AsSpan(3).ContainsAny(s_forbiddenOnWindows);
}
