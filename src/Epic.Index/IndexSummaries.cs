using Epic.Index.Domain;
using Epic.Primitives;

namespace Epic.Index;

/// <summary>
/// Owns summary reservation and completion rules independently of upload admission.
/// </summary>
public sealed class IndexSummaries(IIndexSummaryStore store, IIndexDocumentStore documents)
{
    /// <summary>
    /// Decodes the exact source attached to a reservation.
    /// </summary>
    /// <param name="requestId">The identity of the reservation.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The Markdown text without a leading byte order mark.</returns>
    public async Task<string> ReadSummaryAsync(Guid requestId, CancellationToken cancellationToken) =>
        MarkdownContent.Decode(await store.ReadSummarySourceAsync(requestId, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Reserves a summary only after the source can be read.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document to summarize.</param>
    /// <param name="suggestTitle">Whether the summary may replace the document title.</param>
    /// <param name="cancellationToken">Cancels the source read; the reservation itself is not cancelled once it starts.</param>
    /// <returns>The new reservation.</returns>
    public async Task<IndexSummaryReservation> RequestSummaryAsync(Guid workspaceId, string shortKey, string documentId, bool suggestTitle,
        CancellationToken cancellationToken)
    {
        var id = new DocumentId(documentId);
        _ = MarkdownContent.Decode(await documents.ReadDocumentAsync(workspaceId, shortKey, id, cancellationToken).ConfigureAwait(false));
        var reservation = new IndexSummaryReservation(Guid.NewGuid(), suggestTitle);
        store.ReserveSummary(workspaceId, shortKey, id, reservation);
        return reservation;
    }

    /// <summary>
    /// Reads the durable status of a reservation.
    /// </summary>
    /// <param name="requestId">The identity of the reservation.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Whether the reservation completed, with the current document metadata.</returns>
    public Task<IndexSummaryStatus> SummaryStatusAsync(Guid requestId, CancellationToken cancellationToken) =>
        store.SummaryStatusAsync(requestId, cancellationToken);

    /// <summary>
    /// Validates the authored summary before asking storage to complete the reservation.
    /// </summary>
    /// <param name="requestId">An active or completed reservation identity.</param>
    /// <param name="sentences">One to three nonblank entries, trimmed and joined with spaces; the result must not exceed 700 UTF-16 characters.</param>
    /// <param name="suggestedTitle">An optional title, trimmed and limited to 150 UTF-16 characters; storage applies the reservation's title policy.</param>
    /// <returns>The committed metadata, including the prior result when the reservation is already complete.</returns>
    /// <exception cref="InputRuleException">The sentence list, summary length or title length is invalid.</exception>
    /// <remarks>Sentence punctuation and factual accuracy are not checked.</remarks>
    public IndexDocumentSummary SaveSummary(Guid requestId, string[] sentences, string? suggestedTitle)
    {
        if (sentences is null || sentences.Length is < 1 or > 3 || sentences.Any(string.IsNullOrWhiteSpace))
        {
            throw new InputRuleException("Provide one to three summary sentences.", nameof(sentences));
        }

        var description = string.Join(" ", sentences.Select(sentence => sentence.Trim()));
        if (description.Length > 700)
        {
            throw new InputRuleException("The summary exceeds 700 characters.", nameof(sentences));
        }

        suggestedTitle = suggestedTitle?.Trim();
        if (suggestedTitle?.Length > 150)
        {
            throw new InputRuleException("The suggested title exceeds 150 characters.", nameof(suggestedTitle));
        }

        return store.CompleteSummary(requestId, new(description, suggestedTitle));
    }

}
