using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Compares an index on this PC with the index of the same workspace and short key on the host, and carries what
/// differs from one place to the other.
/// </summary>
/// <remarks>
/// <para>
/// The two places are paired by the workspace ID and the short key and by nothing else. A folder is the same by its
/// name, a document, a dossier and a dossier revision by their ID. Nothing is stored about the pairing: every call
/// reads both places.
/// </para>
/// <para>
/// A dossier is carried over only to the content it was written for. Before that, each source that both places hold is
/// compared by its digest, and a difference makes the document a clash and leaves the dossier. A document that no
/// dossier of the run names is compared by its size alone.
/// </para>
/// <para>
/// Nothing merges. A dossier that changed in both places is left, unless the caller chose for that one dossier:
/// the version of the host on a fetch, or the local version on a publish. Either way the other version stays readable
/// as an earlier revision.
/// </para>
/// <para>
/// Every operation refuses with <see cref="Epic.Index.Domain.IndexRuleException"/> on an installation that is not
/// connected to a host, and passes on what the storages raise.
/// </para>
/// </remarks>
internal interface IIndexPairing
{
    /// <summary>
    /// Compares the two places. Writes nothing on this PC and nothing on the host.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="dossierId">One dossier to compare with the sources it names, or <see langword="null"/> for the whole index.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>Each thing in scope with its state.</returns>
    /// <exception cref="IndexNotFoundException">Neither place holds the index, or neither holds the dossier.</exception>
    Task<IndexComparison> CompareAsync(IndexDestination index, Guid? dossierId, CancellationToken cancellationToken);

    /// <summary>
    /// Compares the two places and plans a publish from the same reading, for a caller that shows both. Writes nothing
    /// on this PC and nothing on the host.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="dossierId">One dossier to compare with the sources it names, or <see langword="null"/> for the whole index.</param>
    /// <param name="publishMine">As in <see cref="PlanAsync"/>.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>
    /// The comparison, and the plan when this PC holds what was asked. Where <see cref="PlanAsync"/> refuses because the
    /// host does not offer an operation, the plan here sends nothing and leaves each thing with that reason: the
    /// comparison still holds, and what is on the host can still be fetched.
    /// </returns>
    /// <exception cref="Epic.Index.Domain.IndexRuleException"><paramref name="publishMine"/> is set without a dossier.</exception>
    /// <exception cref="IndexNotFoundException">Neither place holds the index, or neither holds the dossier.</exception>
    Task<ComparedPlan> CompareWithPlanAsync(IndexDestination index, Guid? dossierId, bool publishMine, CancellationToken cancellationToken);

    /// <summary>
    /// Brings what is only on the host into the local storage, and the newest revision of a dossier where the host is
    /// ahead. Makes the local index when there is none. Never writes to the host.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="dossierId">One dossier to fetch with the sources it names, or <see langword="null"/> for the whole index.</param>
    /// <param name="takeHost">
    /// For one dossier that changed in both places: save the version of the host as the next local revision. It needs
    /// <paramref name="dossierId"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the run. What it stored before stays.</param>
    /// <returns>What was brought, what was already there and what was left, with the reason.</returns>
    /// <exception cref="Epic.Index.Domain.IndexRuleException">
    /// This PC has no workspace with that ID, the host does not offer an operation that the fetch needs, or
    /// <paramref name="takeHost"/> is set without a dossier. Nothing was stored.
    /// </exception>
    /// <exception cref="IndexNotFoundException">The host holds no such index, or no such dossier.</exception>
    Task<IndexTransfer> FetchAsync(IndexDestination index, Guid? dossierId, bool takeHost, CancellationToken cancellationToken);

    /// <summary>
    /// Says what a publish would send and what it would leave. Writes nothing on this PC and nothing on the host.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="dossierId">One dossier to publish with the sources it names, or <see langword="null"/> for the whole index.</param>
    /// <param name="publishMine">
    /// For one dossier that changed in both places: plan the local version as the next revision on the host. It needs
    /// <paramref name="dossierId"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The plan with its digest.</returns>
    /// <exception cref="Epic.Index.Domain.IndexRuleException">
    /// The host does not offer an operation that the publish needs, or <paramref name="publishMine"/> is set without a
    /// dossier.
    /// </exception>
    /// <exception cref="IndexNotFoundException">This PC holds no such index, or no such dossier.</exception>
    Task<PublishPlan> PlanAsync(IndexDestination index, Guid? dossierId, bool publishMine, CancellationToken cancellationToken);

    /// <summary>
    /// Sends what a plan names to the host: the index when the host has none, then folders, documents and the newest
    /// revision of each dossier.
    /// </summary>
    /// <param name="plan">A plan that <see cref="PlanAsync"/> computed in this call of a tool, after its digest was checked.</param>
    /// <param name="beforeHostWrite">
    /// Called before each write to the host. It demands the permission for such a write and draws on its budget, and it
    /// throws when either refuses. The run then stops and reports the rest as left.
    /// </param>
    /// <param name="cancellationToken">Cancels the run. What it stored before stays.</param>
    /// <returns>What was sent, what was already there and what was left, with the reason.</returns>
    /// <exception cref="Epic.Index.Domain.IndexRuleException">
    /// The host does not offer an operation that the plan needs. Nothing was sent, and
    /// <paramref name="beforeHostWrite"/> was not called.
    /// </exception>
    /// <exception cref="IndexStorageException">The host could not be asked what it offers, before the first write.</exception>
    /// <remarks>
    /// Each step is safe to repeat: a folder that exists is not created again, and a document or a revision that is
    /// there under its ID with the same content answers as a repeat. Once the run has begun, a failure of the host or of
    /// <paramref name="beforeHostWrite"/> stops the run and is reported in <see cref="IndexTransfer.Stopped"/>; it is
    /// not thrown, so that what was sent is reported with it. Cancellation is thrown.
    /// </remarks>
    Task<IndexTransfer> PublishAsync(PublishPlan plan, Action beforeHostWrite, CancellationToken cancellationToken);
}
