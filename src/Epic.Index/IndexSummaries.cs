using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Owns summary reservation and completion rules independently of upload admission.
/// </summary>
public sealed class IndexSummaries(IIndexSummaryStore store, IIndexDocumentStore documents)
{
    /// <summary>
    /// Decodes the exact source attached to a reservation.
    /// </summary>
    public string ReadSummary(Guid requestId) => MarkdownContent.Decode(store.ReadSummarySource(requestId));

    /// <summary>
    /// Reserves a summary only after the source can be read.
    /// </summary>
    public IndexSummaryReservation RequestSummary(Guid workspaceId, string shortKey, string documentId, bool suggestTitle)
    {
        var id = new DocumentId(documentId);
        _ = MarkdownContent.Decode(documents.ReadDocument(workspaceId, shortKey, id));
        var reservation = new IndexSummaryReservation(Guid.NewGuid(), suggestTitle);
        store.ReserveSummary(workspaceId, shortKey, id, reservation);
        return reservation;
    }

    /// <summary>
    /// Reads the durable status of a reservation.
    /// </summary>
    public IndexSummaryStatus SummaryStatus(Guid requestId) => store.SummaryStatus(requestId);

    /// <summary>
    /// Validates the authored summary before asking storage to complete the reservation.
    /// </summary>
    /// <param name="requestId">An active or completed reservation identity.</param>
    /// <param name="sentences">One to three nonblank entries, trimmed and joined with spaces; the result must not exceed 700 UTF-16 characters.</param>
    /// <param name="suggestedTitle">An optional title, trimmed and limited to 150 UTF-16 characters; storage applies the reservation's title policy.</param>
    /// <returns>The committed metadata, including the prior result when the reservation is already complete.</returns>
    /// <exception cref="ArgumentException">The sentence list, summary length or title length is invalid.</exception>
    /// <remarks>Sentence punctuation and factual accuracy are not checked.</remarks>
    public IndexDocumentSummary SaveSummary(Guid requestId, string[] sentences, string? suggestedTitle)
    {
        if (sentences is null || sentences.Length is < 1 or > 3 || sentences.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("Provide one to three summary sentences.", nameof(sentences));
        }

        var description = string.Join(" ", sentences.Select(sentence => sentence.Trim()));
        if (description.Length > 700)
        {
            throw new ArgumentException("The summary exceeds 700 characters.", nameof(sentences));
        }

        suggestedTitle = suggestedTitle?.Trim();
        if (suggestedTitle?.Length > 150)
        {
            throw new ArgumentException("The suggested title exceeds 150 characters.", nameof(suggestedTitle));
        }

        return store.CompleteSummary(requestId, new(description, suggestedTitle));
    }

}
