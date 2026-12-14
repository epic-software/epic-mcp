using System.Collections.Immutable;

namespace Epic.Index.Domain;

/// <summary>
/// Keeps an editor-reserved page identity with its authored Markdown and pinned placements.
/// </summary>
public sealed class DossierPage
{
    /// <summary>
    /// The most text that the statements placed on one page may add to it, in UTF-16 characters.
    /// </summary>
    /// <remarks>
    /// A statement is sent once and can be placed many times, so without a bound a small draft makes a page of any
    /// size. A page is read whole before a part of it is taken, and local Epic reads at most 10 MiB of one answer of a
    /// host. JSON writes a character in at most six bytes, so this adds at most 3 MiB to what the draft itself holds.
    /// </remarks>
    public const int MaximumPlacedText = 512 * 1024;

    /// <summary>
    /// Bounds statement expansion for both new pages and pages reused from older revisions.
    /// </summary>
    /// <param name="characters">Total UTF-16 length, counting each placement.</param>
    /// <param name="member">The member naming the statements.</param>
    /// <exception cref="IndexRuleException">The placements exceed the budget for one page.</exception>
    public static void RequirePlacedText(long characters, string member)
    {
        if (characters > MaximumPlacedText)
        {
            throw new IndexRuleException(
                $"The statements placed on one page may add at most {MaximumPlacedText} characters to it, and a statement counts each time it is placed.",
                member);
        }
    }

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
    /// <exception cref="ArgumentNullException">The content is null.</exception>
    /// <exception cref="IndexRuleException">The identity, title, placement entries or offsets are invalid.</exception>
    public DossierPage(Guid id, string title, string content, IEnumerable<StatementPlacement>? statementEmbeds = null)
    {
        if (id == Guid.Empty)
        {
            throw new IndexRuleException("A page ID is required.", nameof(id));
        }

        IndexRuleException.RequireText(title);
        ArgumentNullException.ThrowIfNull(content);
        StatementEmbeds = statementEmbeds?.ToImmutableArray() ?? [];
        if (StatementEmbeds.Any(embed => embed is null))
        {
            throw new IndexRuleException("Embeds cannot contain null entries.", nameof(statementEmbeds));
        }

        MarkdownOffsets.Validate(content, StatementEmbeds.Select(embed => embed.MarkdownOffset), nameof(statementEmbeds));
        Id = id;
        Title = title.Trim();
        Content = content;
    }
}
