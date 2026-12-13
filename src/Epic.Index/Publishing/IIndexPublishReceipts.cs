namespace Epic.Index;

/// <summary>
/// Keeps the receipt of a publish under its plan, so that a repeat after a lost answer asks nobody again.
/// </summary>
/// <remarks>
/// The text that names a plan here also names the host it was sent to, because one plan says nothing about what another
/// host holds. The caller writes that text. A store compares it whole and reads nothing out of it.
/// This is the one thing local Epic stores about an index that lives in two places. What differs between the two is
/// computed for each comparison and is stored nowhere.
/// </remarks>
public interface IIndexPublishReceipts
{
    /// <summary>
    /// Finds the receipt of a publish that completed.
    /// </summary>
    /// <param name="plan">The plan the publish ran and the host it went to, as one text.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The receipt as it was kept, or <see langword="null"/> when no publish completed under that plan.</returns>
    Task<string?> FindAsync(string plan, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps the receipt of a publish that completed. The first receipt under a plan stays.
    /// </summary>
    /// <param name="plan">The plan the publish ran and the host it went to, as one text.</param>
    /// <param name="receipt">The receipt, in its kept form.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>The receipt that is kept under the plan: the given one, or an earlier one.</returns>
    Task<string> KeepAsync(string plan, string receipt, CancellationToken cancellationToken);
}
