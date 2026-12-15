namespace Epic.Index;

/// <summary>
/// A short-lived, read-only credential with which a page reads the Index data of one person from a host.
/// </summary>
/// <remarks>
/// It is a class and not a record, so that no generated text form can put the ticket in a log.
/// </remarks>
public sealed class IndexViewTicket
{
    /// <summary>
    /// Creates the ticket.
    /// </summary>
    /// <param name="ticket">The ticket as the host issued it.</param>
    /// <param name="expiresAt">The moment after which the host no longer accepts it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="ticket"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ticket"/> is empty.</exception>
    public IndexViewTicket(string ticket, DateTimeOffset expiresAt)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        ArgumentOutOfRangeException.ThrowIfZero(ticket.Length, nameof(ticket));
        Ticket = ticket;
        ExpiresAt = expiresAt;
    }

    /// <summary>
    /// Gets the ticket. It is a secret: it goes to the page that reads with it and nowhere else.
    /// </summary>
    public string Ticket { get; }

    /// <summary>
    /// Gets the moment after which the host no longer accepts the ticket.
    /// </summary>
    public DateTimeOffset ExpiresAt { get; }
}
