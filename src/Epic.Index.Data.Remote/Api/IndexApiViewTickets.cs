using Epic.Infra.Hosted.Http;

namespace Epic.Index.Data.Remote.Api;

// The view ticket: a short-lived, read-only credential that the host issues for the page of the Epic app. The ticket is
// a secret like the access token, so no message, log line or text form of this class names it.
internal sealed partial class IndexApi
{
    /// <summary>
    /// The most characters that a view ticket has.
    /// </summary>
    internal const int LongestViewTicket = 512;

    // The fewest characters that a view ticket has.
    private const int ShortestViewTicket = 16;

    // A ticket of the longest length with its expiry fits many times over.
    private const int MaximumViewTicketBytes = 4 * 1024;

    // The longest that a view ticket may stay valid from the moment local Epic receives it. The host decides how long a
    // ticket lasts; local Epic accepts no more than a day.
    private static readonly TimeSpan LongestViewTicketLifetime = TimeSpan.FromHours(24);

    private static readonly IndexApiRefusals s_viewTicketWords = new(
        "The host refused the request for a view ticket.",
        "The host does not issue view tickets.",
        "The host refused the request for a view ticket.");

    /// <summary>
    /// Asks the host for a view ticket of the signed-in person, when the host states that it issues them.
    /// </summary>
    /// <remarks>
    /// A host that does not state the operation, or that speaks a newer contract, is not asked, and there is no ticket.
    /// A ticket is used only when it is 16 to 512 characters of the base64url alphabet, and its expiry is an ISO 8601
    /// moment with <c>Z</c> or an offset that lies after the moment of the answer by the clock of this PC and at most 24
    /// hours after it. Any other answer is refused as an answer that local Epic cannot use, and so is one that repeats
    /// the access token of the request.
    /// </remarks>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The ticket, or <see langword="null"/> when the host does not issue tickets.</returns>
    /// <exception cref="IndexAccessDeniedException">No sign-in is accepted, or the host refused the person.</exception>
    /// <exception cref="IndexStorageException">The host could not be asked, or gave no usable ticket.</exception>
    internal async Task<IndexViewTicket?> IssueViewTicketAsync(CancellationToken cancellationToken)
    {
        OfferedOperations offered = await OfferedAsync(cancellationToken).ConfigureAwait(false);
        if (offered.IsNewer || !offered.Names.Contains(IndexContractOperations.IssueViewTicket))
        {
            return null;
        }

        (HostConnection connection, SentTokens sent) = Open();
        // The request makes a ticket and changes no Index data, so a failure leaves nothing in doubt, as after a read.
        HostAnswer answer = await SendAsync(IndexApiCall.Read,
            () => connection.PostAsync(IndexApiPaths.ViewTickets, Json, MaximumViewTicketBytes, cancellationToken)).ConfigureAwait(false);
        DateTimeOffset received = clock.GetUtcNow();
        ViewTicketAnswer issued = Record<ViewTicketAnswer>(answer, IndexApiCall.Read, sent,
            issued => IsViewTicket(issued.Ticket) && issued.TryReadExpiry(out DateTimeOffset expiry)
                && expiry > received && expiry - received <= LongestViewTicketLifetime,
            static _ => true, s_viewTicketWords);
        return issued.TryReadExpiry(out DateTimeOffset expiresAt) ? new(issued.Ticket, expiresAt) : null;
    }

    private static bool IsViewTicket(string ticket) => ticket.Length is >= ShortestViewTicket and <= LongestViewTicket
        && ticket.All(static character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
}
