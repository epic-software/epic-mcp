using System.Collections.Immutable;
using Epic.Primitives;

namespace Epic.Index.Domain;

/// <summary>
/// Keeps an editor-reserved page identity with its authored Markdown and pinned placements.
/// </summary>
public sealed class DossierPage
{
    /// <summary>
    /// Keeps the page identifiable across saved dossier compositions.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// Normalizes the page label before request hashing and persistence.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// Preserves authored Markdown and its line endings verbatim.
    /// </summary>
    public string Content { get; }

    /// <summary>
    /// Freezes placements so validation cannot be invalidated by the caller.
    /// </summary>
    public ImmutableArray<StatementPlacement> StatementEmbeds { get; }

    /// <summary>
    /// Admits a page only when every placement preserves its Markdown.
    /// </summary>
    /// <exception cref="ArgumentNullException">The title or content is null.</exception>
    /// <exception cref="InputRuleException">The identity, title, placement entries or offsets are invalid.</exception>
    public DossierPage(Guid id, string title, string content, IEnumerable<StatementPlacement>? statementEmbeds = null)
    {
        if (id == Guid.Empty)
        {
            throw new InputRuleException("A page ID is required.", nameof(id));
        }

        InputRuleException.RequireText(title);
        ArgumentNullException.ThrowIfNull(content);
        StatementEmbeds = statementEmbeds?.ToImmutableArray() ?? [];
        if (StatementEmbeds.Any(embed => embed is null))
        {
            throw new InputRuleException("Embeds cannot contain null entries.", nameof(statementEmbeds));
        }

        MarkdownOffsets.Validate(content, StatementEmbeds.Select(embed => embed.MarkdownOffset), nameof(statementEmbeds));
        Id = id;
        Title = title.Trim();
        Content = content;
    }
}
