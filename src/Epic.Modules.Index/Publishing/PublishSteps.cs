using Epic.Index;
using Epic.Mcp;
using Epic.Modules.Index.Pairing;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Holds the steps that a publish passes through either door, the tool of a model and the tool of the Epic view: who
/// may publish, and the run itself.
/// </summary>
/// <remarks>
/// The two tools differ in how they ask the person and in what they answer. What guards the host is the same for
/// both and is held here, so that neither tool can leave out a step that the other has.
/// </remarks>
/// <param name="pairing">Compares the two places and carries what differs.</param>
/// <param name="authorization">The permissions and the budget of the caller.</param>
internal sealed class PublishSteps(IIndexPairing pairing, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Gets the permissions that a publish demands before its first step: to read both places, and to write.
    /// </summary>
    /// <remarks>
    /// A write to the host needs the permission to write next to the permission to share. A publish of the person's
    /// own version of a dossier also writes on this PC.
    /// </remarks>
    internal static IReadOnlyList<string> Actions { get; } = [IndexActions.Read, IndexActions.Write];

    /// <summary>
    /// Lets a caller through who may write to the host. It draws nothing from the budget of such writes.
    /// </summary>
    /// <exception cref="CapabilityDeniedException">The installation does not allow a write to the host.</exception>
    internal void RequireShare()
    {
        if (!authorization.Allows(IndexActions.Share))
        {
            throw new CapabilityDeniedException(IndexActions.Share);
        }
    }

    /// <summary>
    /// Sends what a plan names. Each write to the host demands its permission first, which draws on the budget of
    /// such writes.
    /// </summary>
    /// <param name="plan">The plan, computed in this call, that the person said yes to.</param>
    /// <param name="cancellationToken">Cancels the run. What it sent before stays.</param>
    /// <returns>What was sent, what was already there and what was left.</returns>
    internal Task<IndexTransfer> SendAsync(PublishPlan plan, CancellationToken cancellationToken) =>
        pairing.PublishAsync(plan, () => authorization.Demand(IndexActions.Share), cancellationToken);
}
