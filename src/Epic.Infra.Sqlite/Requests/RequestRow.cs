namespace Epic.Infra.Sqlite;

/// <summary>
/// One row of the record of requests: a typed request that committed.
/// </summary>
/// <remarks>
/// The row is written in the same write as the effect of the request and is never changed. It holds no input of
/// the request: the fingerprint is a digest, and the receipt names addresses and one line that the server wrote.
/// A module reaches the table through <see cref="RequestWriter{TContext}"/> and never through this row.
/// </remarks>
internal sealed class RequestRow
{
    /// <summary>
    /// Gets the ID of the request. Unique in the database, across all request types and modules.
    /// </summary>
    public required Guid RequestId { get; init; }

    /// <summary>
    /// Gets the name of the request type, as it is registered.
    /// </summary>
    public required string Type { get; init; }

    /// <summary>
    /// Gets the version of the contract that the request was sent in.
    /// </summary>
    public required int Version { get; init; }

    /// <summary>
    /// Gets the fingerprint of the request, with the version of its layout. It is never computed again.
    /// </summary>
    public required string Fingerprint { get; init; }

    /// <summary>
    /// Gets the address the request acted on.
    /// </summary>
    public required string Target { get; init; }

    /// <summary>
    /// Gets the workspace of the target, or <see langword="null"/> for a target outside any workspace.
    /// </summary>
    public Guid? WorkspaceId { get; init; }

    /// <summary>
    /// Gets the outcome the first send had, by its name.
    /// </summary>
    public required string Outcome { get; init; }

    /// <summary>
    /// Gets what the request made, as JSON: the effects, with the IDs the server derived in their addresses, and
    /// the difference line. A repeat gets this back.
    /// </summary>
    public required string ReceiptJson { get; init; }

    /// <summary>
    /// Gets the door the request came through, by its name.
    /// </summary>
    public required string Door { get; init; }

    /// <summary>
    /// Gets the identity of the person who asked, as the host knows the person, or <see langword="null"/> on a PC.
    /// </summary>
    public string? Asker { get; init; }

    /// <summary>
    /// Gets whether a person said yes to the request before it ran.
    /// </summary>
    public required bool Confirmed { get; init; }

    /// <summary>
    /// Gets the time of the commit.
    /// </summary>
    public required DateTimeOffset CommittedAt { get; init; }
}
