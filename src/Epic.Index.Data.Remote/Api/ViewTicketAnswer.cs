using System.Globalization;

namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// The answer in which a host issues a view ticket.
/// </summary>
/// <remarks>
/// It is a class and not a record, so that no generated text form can put the ticket in a log. The expiry is kept as
/// the host wrote it, so that a moment without an offset is refused and never read as the local time of this PC.
/// </remarks>
/// <param name="ticket">The ticket as the host issued it.</param>
/// <param name="expiresAt">The moment after which the host no longer accepts it, as the host wrote it.</param>
internal sealed class ViewTicketAnswer(string ticket, string expiresAt)
{
    /// <summary>
    /// Gets the ticket.
    /// </summary>
    public string Ticket { get; } = ticket;

    /// <summary>
    /// Gets the moment after which the host no longer accepts the ticket, as the host wrote it.
    /// </summary>
    public string ExpiresAt { get; } = expiresAt;

    /// <summary>
    /// Reads the expiry: an ISO 8601 moment that ends in <c>Z</c> or in an offset such as <c>+01:00</c>.
    /// </summary>
    /// <param name="expiry">The moment, when it could be read.</param>
    /// <returns><see langword="true"/> when the expiry is such a moment.</returns>
    internal bool TryReadExpiry(out DateTimeOffset expiry)
    {
        expiry = default;
        int time = ExpiresAt.IndexOf('T', StringComparison.Ordinal);
        return time > 0 && (ExpiresAt.EndsWith('Z') || HasOffset(ExpiresAt.AsSpan(time)))
            && DateTimeOffset.TryParse(ExpiresAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out expiry);
    }

    // An offset closes the time of day: a sign, the hours, a colon and the minutes.
    private static bool HasOffset(ReadOnlySpan<char> time) => time.Length >= 6 && time[^6] is '+' or '-'
        && char.IsAsciiDigit(time[^5]) && char.IsAsciiDigit(time[^4]) && time[^3] == ':' && char.IsAsciiDigit(time[^2]) && char.IsAsciiDigit(time[^1]);
}
