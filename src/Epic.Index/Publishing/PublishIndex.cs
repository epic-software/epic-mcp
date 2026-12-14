using Epic.Index.Pairing;
using Epic.Mcp;

namespace Epic.Index;

/// <summary>
/// Distinguishes a decision made during this call from one made before its comparison.
/// </summary>
public enum PublishDecision
{
    /// <summary>
    /// The client cannot obtain an answer.
    /// </summary>
    Unavailable,

    /// <summary>
    /// The person refused the transfer.
    /// </summary>
    Declined,

    /// <summary>
    /// The comparison predates approval and must be repeated.
    /// </summary>
    Approved,

    /// <summary>
    /// The caller brought an answer for this plan into the call.
    /// </summary>
    ApprovedBeforeComparison
}

/// <summary>
/// Obtains the person's decision for the exact contents of a preview.
/// </summary>
public interface IPublishConfirmation
{
    /// <summary>
    /// Returns how the person answered, including whether the answer preceded this comparison.
    /// </summary>
    ValueTask<PublishDecision> AskAsync(PublishPlan plan, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps the publish result independent of the model receipt and view payload formats.
/// </summary>
public closed record class PublishOutcome
{
    private PublishOutcome() { }

    /// <summary>
    /// The plan changed. A concurrent or completed publication may account for the difference.
    /// </summary>
    public sealed record Changed(IndexPublishReceipt? Receipt) : PublishOutcome;

    /// <summary>
    /// The person declined the plan.
    /// </summary>
    public sealed record Declined : PublishOutcome;

    /// <summary>
    /// The client could not ask the person.
    /// </summary>
    public sealed record Unavailable(PublishPlan Plan) : PublishOutcome;

    /// <summary>
    /// Reports each step, including an empty comparison or interrupted transfer.
    /// </summary>
    public sealed record Result(IndexTransfer Transfer, bool Dispatched) : PublishOutcome;
}

/// <summary>
/// Associates a durable caller's receipt store with the canonical plan and host it tracks.
/// </summary>
public sealed record PublishHistory(IIndexPublishReceipts Store, string Key);

/// <summary>
/// Permits a host write only for an authorized, current plan the person approved.
/// </summary>
/// <param name="pairing">Compares retained revisions and transfers approved items in dependency order.</param>
/// <param name="access">Enforces the workspace scope before looking up a receipt.</param>
/// <param name="authorization">Enforces permissions and charges each host write.</param>
public sealed class PublishIndex(IIndexPairing pairing, IIndexAccess access, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Executes one preview. Only durable callers supply a receipt store and a host-scoped key.
    /// </summary>
    public async Task<PublishOutcome> ExecuteAsync(PublishPlanReference reference, IPublishConfirmation confirmation,
        CancellationToken cancellationToken, PublishHistory? history = null,
        Action? dispatchCancelled = null)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(confirmation);
        authorization.Demand(IndexActions.Read);
        authorization.Demand(IndexActions.Write);
        if (!authorization.Allows(IndexActions.Share))
        {
            throw new CapabilityDeniedException(IndexActions.Share);
        }

        await access.RequireIndexAsync(reference.Index.WorkspaceId, reference.Index.ShortKey, cancellationToken).ConfigureAwait(false);
        IndexPublishReceipt? earlier = await ReceiptAsync().ConfigureAwait(false);
        PublishPlan? current = await CompareAsync().ConfigureAwait(false);
        if (current is null)
        {
            return new PublishOutcome.Changed(await ReceiptAsync().ConfigureAwait(false));
        }

        if (current.WouldSend.Count == 0)
        {
            return new PublishOutcome.Result(new(current.Index, current.DossierId, current.WouldLeave), Dispatched: false);
        }

        authorization.RequireBudget(IndexActions.Share);
        switch (await confirmation.AskAsync(current, cancellationToken).ConfigureAwait(false))
        {
            case PublishDecision.Declined:
                return new PublishOutcome.Declined();
            case PublishDecision.Approved:
                current = await CompareAsync().ConfigureAwait(false);
                if (current is null)
                {
                    return new PublishOutcome.Changed(await ReceiptAsync().ConfigureAwait(false));
                }

                break;
            case PublishDecision.ApprovedBeforeComparison:
                break;
            default:
                return new PublishOutcome.Unavailable(current);
        }

        // A restored host can match an earlier plan again. Remove only the revision observed
        // before validation, so a concurrent publisher's newer receipt survives.
        if (history is not null && earlier is not null)
        {
            await history.Store.ForgetAsync(history.Key, earlier.Revision, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            IndexTransfer sent = await pairing.PublishAsync(current, () => authorization.Demand(IndexActions.Share), cancellationToken)
                .ConfigureAwait(false);
            return new PublishOutcome.Result(sent, Dispatched: true);
        }
        catch (OperationCanceledException)
        {
            dispatchCancelled?.Invoke();
            throw;
        }

        async Task<PublishPlan?> CompareAsync()
        {
            PublishPlan plan = await pairing.PlanAsync(reference.Index, reference.DossierId, reference.PublishMine, cancellationToken)
                .ConfigureAwait(false);
            return string.Equals(plan.Digest, reference.Digest, StringComparison.OrdinalIgnoreCase) ? plan : null;
        }

        Task<IndexPublishReceipt?> ReceiptAsync() => history is null
            ? Task.FromResult<IndexPublishReceipt?>(null)
            : history.Store.FindAsync(history.Key, cancellationToken);
    }
}
