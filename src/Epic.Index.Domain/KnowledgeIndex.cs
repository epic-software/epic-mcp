namespace Epic.Index.Domain;

/// <summary>
/// Owns the identity and metadata of a workspace index. Folder uniqueness is checked against retained names.
/// </summary>
public sealed class KnowledgeIndex
{
    /// <summary>
    /// The longest title a new index may have, in characters.
    /// </summary>
    public const int MaximumTitleLength = 200;

    /// <summary>
    /// The longest description a new index may have, in characters.
    /// </summary>
    public const int MaximumDescriptionLength = 2000;

    /// <summary>
    /// What a caller is told when an index already has a folder under a name, compared without case.
    /// </summary>
    public const string FolderNameInUse = "The folder name is already in use in this index.";

    /// <summary>
    /// Scopes the index to the workspace that owns it.
    /// </summary>
    public Guid WorkspaceId { get; }

    /// <summary>
    /// Keeps index lookup independent of its display title within the workspace.
    /// </summary>
    public string ShortKey { get; }

    /// <summary>
    /// Identifies the index in workspace navigation.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// Describes the material the index collects.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Establishes an index with a stable workspace-relative key.
    /// </summary>
    /// <param name="workspaceId">A nonempty workspace identity.</param>
    /// <param name="shortKey">One to 20 lowercase ASCII letters, digits or hyphens, excluding Windows device names.</param>
    /// <param name="title">A nonblank display title.</param>
    /// <param name="description">A non-null description; an empty value is allowed.</param>
    /// <exception cref="ArgumentNullException">The description is null.</exception>
    /// <exception cref="IndexRuleException">The workspace identity, key or title is invalid.</exception>
    public KnowledgeIndex(Guid workspaceId, string shortKey, string title, string description)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new IndexRuleException("A workspace identity is required.", nameof(workspaceId));
        }

        UploadName.Validate(shortKey, nameof(shortKey));
        if (shortKey.Length > 20 ||
            !shortKey.All(static character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
        {
            throw new IndexRuleException("Use up to 20 lowercase ASCII letters, digits or hyphens.", nameof(shortKey));
        }

        IndexRuleException.RequireText(title);
        ArgumentNullException.ThrowIfNull(description);

        WorkspaceId = workspaceId;
        ShortKey = shortKey;
        Title = title;
        Description = description;
    }

    /// <summary>
    /// Creates a new index. A title and a description are bounded here, so that a list of indexes stays within what a
    /// client reads in one answer. An index that was stored before the bounds existed is read through the constructor and stays usable.
    /// </summary>
    /// <param name="workspaceId">The workspace of the index.</param>
    /// <param name="shortKey">The key of the index in its workspace.</param>
    /// <param name="title">The title, up to <see cref="MaximumTitleLength"/> characters.</param>
    /// <param name="description">The description, up to <see cref="MaximumDescriptionLength"/> characters.</param>
    /// <returns>The new index.</returns>
    /// <exception cref="IndexRuleException">A value breaks a rule of an index.</exception>
    public static KnowledgeIndex Create(Guid workspaceId, string shortKey, string title, string description)
    {
        var index = new KnowledgeIndex(workspaceId, shortKey, title, description);
        if (title.Length > MaximumTitleLength)
        {
            throw new IndexRuleException($"Use a title of up to {MaximumTitleLength} characters.", nameof(title));
        }

        if (description.Length > MaximumDescriptionLength)
        {
            throw new IndexRuleException($"Use a description of up to {MaximumDescriptionLength} characters.", nameof(description));
        }

        return index;
    }
}
