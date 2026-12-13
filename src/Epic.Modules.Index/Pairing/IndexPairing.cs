using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Compares, fetches and publishes over the two storages of one installation.
/// </summary>
/// <param name="storages">The storages of the installation: the database on this PC and, when connected, the host.</param>
internal sealed class IndexPairing(IndexStorages storages) : IIndexPairing
{
    /// <inheritdoc/>
    public Task<IndexComparison> CompareAsync(IndexDestination index, Guid? dossierId, CancellationToken cancellationToken) =>
        throw NotBuilt();

    /// <inheritdoc/>
    public Task<IndexTransfer> FetchAsync(IndexDestination index, Guid? dossierId, bool takeHost, CancellationToken cancellationToken) =>
        throw NotBuilt();

    /// <inheritdoc/>
    public Task<PublishPlan> PlanAsync(IndexDestination index, Guid? dossierId, bool publishMine, CancellationToken cancellationToken) =>
        throw NotBuilt();

    /// <inheritdoc/>
    public Task<IndexTransfer> PublishAsync(PublishPlan plan, Action beforeHostWrite, CancellationToken cancellationToken) =>
        throw NotBuilt();

    private NotSupportedException NotBuilt() => new($"The pairing over {storages.GetType().Name} is not built yet.");
}
