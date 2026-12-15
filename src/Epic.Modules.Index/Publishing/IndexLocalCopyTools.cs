using System.ComponentModel;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Pairing;
using Epic.Mcp;
using Epic.Modules.Index.Pairing;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Offers the Epic view the three tools for the copy of a host index on this PC: compare, fetch and publish.
/// </summary>
/// <remarks>
/// <para>
/// The three are for the app view only. They return JSON in structured content with a declared output schema, and
/// their failures become error tool results through <see cref="IndexToolEnvelope"/>, as those of the other view tools.
/// A model has tools of its own for the same operations, which return text.
/// </para>
/// <para>
/// A publish asks the person through the client when the client can ask, and then ignores its <c>confirmed</c>
/// argument. A client that cannot ask gets the question back, and the view shows it in a dialog of its own and calls
/// again with <c>confirmed</c> set. An MCP Apps host never offers an app-only tool to a model, and the tool boundary
/// refuses it to a client without MCP Apps support, so a model cannot set that argument.
/// </para>
/// <para>
/// The tools are registered in every installation. On an installation that is not connected to a host the pairing
/// refuses each of them.
/// </para>
/// </remarks>
/// <param name="pairing">Compares the two places and carries what differs.</param>
/// <param name="indexAccess">Checks that the local index is available to this caller.</param>
/// <param name="authorization">The permissions and the budget of the caller.</param>
/// <param name="storages">Identifies the host whose receipt may need invalidation.</param>
/// <param name="receipts">The model's completed publishes, when retained by this installation.</param>
internal sealed partial class IndexLocalCopyTools(IIndexPairing pairing, IIndexAccess indexAccess, ICapabilityAuthorization authorization,
    IndexStorages storages, IIndexPublishReceipts? receipts = null)
{
    /// <summary>
    /// Names the app tool that compares an index on this PC with the host.
    /// </summary>
    internal const string CompareName = "index_local_copy_compare";

    /// <summary>
    /// Names the app tool that brings what is only on the host into the copy on this PC.
    /// </summary>
    internal const string FetchName = "index_local_copy_fetch";

    /// <summary>
    /// Names the app tool that sends local changes to the host.
    /// </summary>
    internal const string PublishName = "index_local_copy_publish";

    private const string NotAPlan = "That text is not a plan. Compare again and pass the plan of the comparison unchanged.";

    private const string PlanChanged =
        "Either place changed since the comparison, or somebody signed in again on this PC, so the plan no longer holds. This call " +
        "sent nothing: compare again to see what a publish would send now.";

    private const string Declined = "The person declined the publish. Nothing was sent.";

    /// <summary>
    /// Compares an index on this PC with the host and says what a publish would send and leave.
    /// </summary>
    /// <remarks>
    /// The comparison and the plan come from one reading of the two places. When this PC does not hold the index, or
    /// not the dossier, there is nothing to publish and the comparison is returned without a plan.
    /// </remarks>
    /// <param name="workspaceId">ID of the workspace that owns the index, in both places.</param>
    /// <param name="shortKey">Key of the index within the workspace, in both places.</param>
    /// <param name="dossierId">ID of one dossier to compare with the sources it names. Omit or pass null for the whole index.</param>
    /// <param name="publishMine">For one dossier that changed in both places: plan the local version as the next revision on the host. It needs dossierId.</param>
    /// <param name="forFetch">Skip publish planning when the view only needs to check whether the local workspace exists.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>Each thing in scope with its state, and what a publish would send and leave.</returns>
    [McpServerTool(Name = CompareName, Title = "Compare a local copy with the host", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(LocalCopyComparisonResult))]
    [Description("For the Epic view: compares an index on this PC with the index of the same workspace and short key on the host, and says what a publish would send and what it would leave. Changes nothing in either place.")]
    public partial ValueTask<CallToolResult> Compare(Guid workspaceId, string shortKey, Guid? dossierId = null, bool publishMine = false, bool forFetch = false,
        CancellationToken cancellationToken = default) =>
        IndexToolEnvelope.Instance.RunAsync(authorization, [IndexActions.Read], writes: false, async () =>
        {
            if (forFetch && publishMine)
            {
                throw new IndexRuleException("A fetch cannot plan a publish.", nameof(publishMine));
            }

            var index = new IndexDestination(workspaceId, shortKey);
            ComparedPlan result = forFetch
                ? new(await pairing.CompareAsync(index, dossierId, cancellationToken), null)
                : await pairing.CompareWithPlanAsync(index, dossierId, publishMine, cancellationToken);
            return LocalCopyComparisonResult.From(result);
        });

    /// <summary>
    /// Brings what is only on the host into the copy of an index on this PC.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index, in both places.</param>
    /// <param name="shortKey">Key of the index within the workspace, in both places.</param>
    /// <param name="dossierId">ID of one dossier to fetch with the sources it names. Omit or pass null for the whole index.</param>
    /// <param name="takeHost">For one dossier that changed in both places: save the version of the host as the next local revision. It needs dossierId.</param>
    /// <param name="cancellationToken">Cancels the run. What it stored before stays.</param>
    /// <returns>Every thing of the run and what happened to it.</returns>
    [McpServerTool(Name = FetchName, Title = "Fetch into a local copy", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(LocalCopyTransferResult))]
    [Description("For the Epic view: brings what is only on the host into the copy of an index on this PC, and makes the copy when there is none. Writes nothing to the host and overwrites nothing local. A run that stopped before its end returns what it stored, with complete false.")]
    public partial ValueTask<CallToolResult> Fetch(Guid workspaceId, string shortKey, Guid? dossierId = null, bool takeHost = false,
        CancellationToken cancellationToken = default) =>
        IndexToolEnvelope.Instance.RunAsync(authorization, [IndexActions.Read, IndexActions.Write], writes: true, async () =>
            Report(await pairing.FetchAsync(new(workspaceId, shortKey), dossierId, takeHost, cancellationToken)));

    /// <summary>
    /// Sends what a plan names to the host, after the person said yes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The installation must allow a write, and a write to the host, before anything else happens. That check draws
    /// nothing from the budget of writes to the host: each write demands its permission and draws on the budget, after
    /// the yes. Nothing is kept of a publish from the view, so a repeat compares again.
    /// </para>
    /// <para>
    /// What is sent is a plan that was computed after the yes and has the digest of the plan that the person saw. When
    /// the client answers within the call, the plan is computed again after the answer. When the yes comes with the
    /// call, from a client that brings its answer along or from the dialog of the view, the plan of this call is it.
    /// </para>
    /// </remarks>
    /// <param name="plan">The plan from index_local_copy_compare, unchanged.</param>
    /// <param name="requestContext">The request, which carries what the client can do and the person's answer.</param>
    /// <param name="cancellationToken">Cancels the run. What it sent before stays.</param>
    /// <param name="confirmed">Used only when this client cannot ask the person itself: true after an earlier result had requiresConfirmation true and the person agreed in the dialog of the view. When the client can ask, Epic asks the person and ignores this value.</param>
    /// <returns>Every thing of the run and what happened to it, or the question that waits for the person.</returns>
    [McpServerTool(Name = PublishName, Title = "Publish a local copy to the host", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(LocalCopyTransferResult))]
    [Description("For the Epic view: sends what the plan of a comparison names to the host, where everyone who signs in there reads it. Epic asks the person through the client first. A client that cannot ask gets requiresConfirmation true with the question: show it, and call again with confirmed true only after the person agreed. Refused when either place changed since the comparison.")]
    public partial ValueTask<CallToolResult> Publish(string plan, RequestContext<CallToolRequestParams> requestContext,
        CancellationToken cancellationToken, bool confirmed = false) =>
        IndexToolEnvelope.Instance.RunAsync(authorization, [], writes: true, async () =>
        {
            PublishPlanReference reference = PublishPlanText.Read(plan) ?? throw new IndexRuleException(NotAPlan, PairingRefusals.Plan);
            var publish = new PublishIndex(pairing, indexAccess, authorization);
            PublishHistory? history = receipts is null ? null : new(receipts, PublishPlanText.KeptUnder(PublishPlanText.Write(reference), storages.HostAddress));
            PublishOutcome outcome = await publish.ExecuteAsync(reference, new PublishConfirmation(requestContext, confirmed), cancellationToken, history);
            return outcome switch
            {
                PublishOutcome.Changed => throw new IndexRuleException(PlanChanged, PairingRefusals.Plan),
                PublishOutcome.Declined => ToolResults.Error(ModuleFailure.Forbidden, Declined, WriteOutcome.Rejected),
                PublishOutcome.Unavailable pending => ToolResults.Ok(LocalCopyTransferResult.Pending(pending.Plan, PublishQuestion.Of(pending.Plan))),
                PublishOutcome.Result result => ToolResults.Ok(Report(result.Transfer)),
                _ => throw new InvalidOperationException("Unknown publish outcome.")
            };
        });

    // A run that stopped is a result: the view shows what was stored and the message of what stopped it.
    private static LocalCopyTransferResult Report(IndexTransfer transfer) =>
        LocalCopyTransferResult.From(transfer, TransferReceipts.Stopped(transfer) is { } stopped
            ? TransferReceipts.StopMessage(transfer, stopped.Failure)
            : null);
}
