namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Retains the receipt of a publish that completed, so a repeat of the same plan gets the same answer.
/// </summary>
/// <remarks>
/// The row is written once and never changed. It names no index in a column of its own: the plan holds the
/// address of the index it was made for.
/// </remarks>
internal sealed class IndexPublishReceiptRow
{
    /// <summary>
    /// The plan the publish ran and the host it went to, as one text. The key: one receipt per plan and host.
    /// </summary>
    public required string Plan { get; init; }

    /// <summary>
    /// The receipt, in the form the caller gave it to be kept.
    /// </summary>
    public required string ReceiptJson { get; init; }

    /// <summary>
    /// The time the receipt was kept.
    /// </summary>
    public required DateTimeOffset KeptAtUtc { get; init; }
}
