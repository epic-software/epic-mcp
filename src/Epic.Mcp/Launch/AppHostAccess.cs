namespace Epic.Mcp.Launch;

/// <summary>
/// The host that a view of the app may read from itself, with the ticket that the host accepts for it.
/// </summary>
/// <remarks>
/// It is a class and not a record, so that no generated text form can put the ticket in a log.
/// </remarks>
public sealed class AppHostAccess
{
    /// <summary>
    /// Creates the access.
    /// </summary>
    /// <param name="origin">The origin of the host, as the resource of the app declares it.</param>
    /// <param name="ticket">The short-lived, read-only ticket that the host issued.</param>
    /// <param name="expiresAt">The moment after which the host no longer accepts the ticket.</param>
    /// <exception cref="ArgumentException"><paramref name="origin"/> or <paramref name="ticket"/> is <see langword="null"/> or blank.</exception>
    public AppHostAccess(string origin, string ticket, DateTimeOffset expiresAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(origin);
        ArgumentException.ThrowIfNullOrWhiteSpace(ticket);
        Origin = origin;
        Ticket = ticket;
        ExpiresAt = expiresAt;
    }

    /// <summary>
    /// Gets the origin of the host.
    /// </summary>
    public string Origin { get; }

    /// <summary>
    /// Gets the ticket. It is a secret: it goes to the app in the metadata of the launch and nowhere else.
    /// </summary>
    public string Ticket { get; }

    /// <summary>
    /// Gets the moment after which the host no longer accepts the ticket.
    /// </summary>
    public DateTimeOffset ExpiresAt { get; }
}
