using Epic.Index;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Keeps the receipts of publishes in memory, counts the lookups and fails a write when a test asks for it.
/// </summary>
internal sealed class InMemoryPublishReceipts : IIndexPublishReceipts
{
    private readonly Dictionary<string, string> _kept = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the kept receipts by the text of their plan.
    /// </summary>
    internal IReadOnlyDictionary<string, string> Kept => _kept;

    /// <summary>
    /// Gets how often a receipt was looked up.
    /// </summary>
    internal int Lookups { get; private set; }

    /// <summary>
    /// Gets or sets what a write fails with, or <see langword="null"/> for a storage that works.
    /// </summary>
    internal IndexStorageException? Failure { get; set; }

    /// <inheritdoc/>
    public Task<string?> FindAsync(string plan, CancellationToken cancellationToken)
    {
        Lookups++;
        return Task.FromResult(_kept.GetValueOrDefault(plan));
    }

    /// <inheritdoc/>
    public Task<string> KeepAsync(string plan, string receipt, CancellationToken cancellationToken)
    {
        if (Failure is { } failure)
        {
            return Task.FromException<string>(failure);
        }

        _kept.TryAdd(plan, receipt);
        return Task.FromResult(_kept[plan]);
    }

    /// <inheritdoc/>
    public Task ForgetAsync(string plan, CancellationToken cancellationToken)
    {
        _kept.Remove(plan);
        return Task.CompletedTask;
    }
}
