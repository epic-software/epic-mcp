namespace Epic.Index;

/// <summary>
/// Keeps the receipt of a publish under its plan, so that a repeat after a lost answer asks nobody again.
/// </summary>
/// <remarks>
/// This is the one thing local Epic stores about an index that lives in two places. What differs between the two is
/// computed for each comparison and is stored nowhere.
/// </remarks>
public interface IIndexPublishReceipts
{
    /// <summary>
    /// Finds the receipt of a publish that completed.
    /// </summary>
    /// <param name="plan">The plan the publish ran.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The receipt as it was kept, or <see langword="null"/> when no publish completed under that plan.</returns>
    Task<string?> FindAsync(string plan, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps the receipt of a publish that completed. The first receipt under a plan stays.
    /// </summary>
    /// <param name="plan">The plan the publish ran.</param>
    /// <param name="receipt">The receipt, in its kept form.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>The receipt that is kept under the plan: the given one, or an earlier one.</returns>
    Task<string> KeepAsync(string plan, string receipt, CancellationToken cancellationToken);
}
