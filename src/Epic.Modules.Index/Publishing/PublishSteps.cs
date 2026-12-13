using Epic.Index;
using Epic.Mcp;
using Epic.Modules.Index.Pairing;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Holds the steps that a publish passes through either door, the tool of a model and the tool of the Epic view: who
/// may publish, whether a plan still holds, and the run itself.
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
    /// Refuses while the budget of writes to the host is spent, so that the person is not asked for what cannot start.
    /// It draws nothing from that budget: one that runs out after the question still stops the run.
    /// </summary>
    /// <exception cref="Exception">The budget is spent. The refusal implements <see cref="IBudgetRefusal"/> and says how long to wait.</exception>
    internal void RequireBudget() => authorization.RequireBudget(IndexActions.Share);

    /// <summary>
    /// Computes a plan again from what the two places hold now.
    /// </summary>
    /// <param name="plan">What the text of the plan names.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The plan, or <see langword="null"/> when its digest differs, because either place changed since the plan was made.</returns>
    internal async Task<PublishPlan?> FindPlanAsync(PublishPlanReference plan, CancellationToken cancellationToken)
    {
        PublishPlan current = await pairing.PlanAsync(plan.Index, plan.DossierId, plan.PublishMine, cancellationToken);
        return string.Equals(current.Digest, plan.Digest, StringComparison.OrdinalIgnoreCase) ? current : null;
    }

    /// <summary>
    /// Gets the plan to send after the person said yes: one that was computed after that yes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A question can stay open for as long as the person likes, and either place can change in the meantime. A client
    /// that answers within the call makes the call wait, so the plan is computed again here.
    /// </para>
    /// <para>
    /// On the protocol revision that answers with an input-required result nothing waits: the client calls again and
    /// brings the answer along. Every plan of that call was computed after the yes, so the plan the caller holds is
    /// returned and the two places are not read twice. A client of an earlier revision has no such answer to bring.
    /// </para>
    /// </remarks>
    /// <param name="asked">The plan that the question was about, computed in this call.</param>
    /// <param name="plan">What the text of the plan names.</param>
    /// <param name="request">The request, which holds the answer when the client brought it along.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The plan to send, or <see langword="null"/> when either place changed while the question was open.</returns>
    internal async Task<PublishPlan?> PlanAfterTheYesAsync(PublishPlan asked, PublishPlanReference plan, RequestContext<CallToolRequestParams> request,
        CancellationToken cancellationToken) =>
        request.Params?.InputResponses?.ContainsKey(PersonConfirmation.InputKey) == true ? asked : await FindPlanAsync(plan, cancellationToken);

    /// <summary>
    /// Sends what a plan names. Each write to the host demands its permission first, which draws on the budget of
    /// such writes.
    /// </summary>
    /// <param name="plan">The plan that the person said yes to, computed in this call and after that yes.</param>
    /// <param name="cancellationToken">Cancels the run. What it sent before stays.</param>
    /// <returns>What was sent, what was already there and what was left.</returns>
    internal Task<IndexTransfer> SendAsync(PublishPlan plan, CancellationToken cancellationToken) =>
        pairing.PublishAsync(plan, () => authorization.Demand(IndexActions.Share), cancellationToken);
}
