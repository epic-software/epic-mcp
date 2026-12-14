using System.Text;
using System.Text.Json;
using Epic.Index.Domain;
using Epic.Index.Lists;

namespace Epic.Index;

/// <summary>
/// Keeps new dossier revisions within the same byte budget the connector reads for a record.
/// </summary>
public static class DossierAnswerBounds
{
    /// <summary>
    /// The most bytes in a dossier record, including the JSON written by the host.
    /// </summary>
    public const int MaximumRecordBytes = (int)MarkdownDocument.MaximumSize + 1024;

    private const int MaximumDisplayCharacters = 2048;

    /// <summary>
    /// Checks the edit draft and rendered views before saving an admitted composition.
    /// </summary>
    public static void RequireFits(DossierRevision revision, DossierSource[] sources, CancellationToken cancellationToken) =>
        RequireFits(DossierMapping.ToDraft(revision), sources, cancellationToken);

    /// <summary>
    /// Checks a saved draft with its proposed attachment or summary before making a successor.
    /// </summary>
    /// <remarks>
    /// Page revision IDs have a fixed wire size. Use a placeholder here because storage assigns them after admission.
    /// </remarks>
    public static void RequireFits(DossierDraft draft, DossierSource[] sources, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireRecord(draft with { ExpectedRevisionId = draft.RevisionId });
        Dictionary<Guid, DossierStatementDraft> claims = (draft.Statements ?? []).ToDictionary(static statement => statement.RevisionId);
        DossierPageRead main = Render(draft.MainPage);
        var links = new DossierLink[draft.Subpages.Length];
        for (int position = 0; position < links.Length; position++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DossierLinkDraft link = draft.Subpages[position];
            RequireRecord(Render(link.Page));
            // False occupies one more byte than true, so the estimate also covers the persisted flag.
            links[position] = new(link.Page.Id, Guid.Empty, link.Page.Title, link.WhenToRead, link.ParentPageId, HasContent: false);
        }

        RequireRecord(new DossierRead(new(draft.DossierId, draft.RevisionId, draft.Title, draft.Description ?? ""),
            draft.ExecutiveSummary, main, links, sources));

        DossierPageRead Render(DossierPageDraft page)
        {
            DossierEmbedDraft[] embeds = page.Embeds ?? [];
            DossierStatementDraft[] statements = [.. embeds.Select(static embed => embed.StatementRevisionId)
                .Distinct().Select(id => claims[id])];
            // An attachment can reuse a retained page that predates the placement limit.
            DossierPage.RequirePlacedText(embeds.Sum(embed => (long)claims[embed.StatementRevisionId].Markdown.Length), nameof(statements));
            return RenderPage(new(page.Id, Guid.Empty, page.Title, page.Markdown, embeds), statements);
        }
    }

    /// <summary>
    /// Keeps a historical title or description readable in a list without losing its revision or cursor.
    /// </summary>
    internal static DossierEntry ListEntry(DossierEntry entry)
    {
        // Reserve room for the list envelope and its continuation, including an escaped cursor.
        const int envelope = 1024;
        const int largestEntry = IndexListPages.MaximumPageBytes - envelope;
        if ((long)entry.Title.Length + entry.Description.Length <= (largestEntry - envelope) / 6 || Bytes(entry) <= largestEntry)
        {
            return entry;
        }

        return entry with { Title = DisplayText(entry.Title), Description = DisplayText(entry.Description) };
    }

    internal static string DisplayText(string text)
    {
        if (text.Length <= MaximumDisplayCharacters)
        {
            return text;
        }

        int length = MaximumDisplayCharacters - 1;
        if (char.IsHighSurrogate(text[length - 1]) && char.IsLowSurrogate(text[length]))
        {
            length--;
        }

        return text[..length] + "…";
    }

    internal static int Bytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web).Length;

    internal static DossierPageRead RenderPage(DossierPageSnapshot page, DossierStatementDraft[] statements)
    {
        Dictionary<Guid, DossierStatementDraft> claims = statements.ToDictionary(static statement => statement.RevisionId);
        var markdown = new StringBuilder();
        var cursor = 0;
        foreach (DossierEmbedDraft embed in page.Embeds)
        {
            markdown.Append(page.Markdown, cursor, embed.Offset - cursor).Append(claims[embed.StatementRevisionId].Markdown);
            cursor = embed.Offset;
        }
        markdown.Append(page.Markdown, cursor, page.Markdown.Length - cursor);
        return new(page.Id, page.RevisionId, page.Title, markdown.ToString(), statements);
    }

    private static void RequireRecord<T>(T value)
    {
        if (Bytes(value) > MaximumRecordBytes)
        {
            throw new IndexRuleException("The saved dossier would be too large to read. Shorten its text, remove unused sources, or split it into smaller dossiers.");
        }
    }
}
