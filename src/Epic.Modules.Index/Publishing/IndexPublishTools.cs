using System.ComponentModel;
using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp;
using Epic.Modules.Index.Pairing;
using Epic.Requests;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Offers a model the three tools that carry an index between this PC and the host: fetch, the preview of a publish,
/// and the publish.
/// </summary>
/// <remarks>
/// <para>
/// The three return text only: no structured content and no output schema, as the tools of typed requests do. A fetch
/// and a publish answer with a receipt of the request library. A refusal is an error result whose text is the receipt
/// and whose metadata carries the failure, as every other failed Index tool call does.
/// </para>
/// <para>
/// A model writes on this PC only. The publish is its one door to the host, and that door asks the person: nothing is
/// sent before the person said yes through the client, and a client that cannot ask gets a refusal. The tool has no
/// argument that stands for the yes, because a model can set an argument itself.
/// </para>
/// <para>
/// The tools are registered in every installation. On an installation that is not connected to a host the pairing
/// refuses each of them. Whether a call reaches outside the PC is declared where the tools are registered.
/// </para>
/// <para>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text of a
/// method into the input schema, where a model reads it.
/// </para>
/// </remarks>
/// <param name="pairing">Compares the two places and carries what differs.</param>
/// <param name="storages">The storages of the installation. The host address scopes its kept receipts.</param>
/// <param name="indexAccess">Checks that the local index the plan names is available to the caller.</param>
/// <param name="authorization">The permissions and the budget of the caller.</param>
/// <param name="recorder">Takes the record of each fetch and each publish.</param>
/// <param name="receipts">
/// Keeps the receipt of a publish that completed, under its plan and its host. A host that composes the module without the SQL
/// storage has none: a publish then works and keeps nothing. A repeat of it is refused, because the host changed with
/// the first call, and does not get the first receipt.
/// </param>
internal sealed partial class IndexPublishTools(IIndexPairing pairing, IndexStorages storages, IIndexAccess indexAccess, ICapabilityAuthorization authorization,
    IRequestRecorder recorder, IIndexPublishReceipts? receipts = null)
{
    /// <summary>
    /// Names the tool that brings what is only on the host into the copy on this PC.
    /// </summary>
    internal const string FetchName = "index_fetch";

    /// <summary>
    /// Names the tool that says what a publish would send.
    /// </summary>
    internal const string PreviewName = "index_publish_preview";

    /// <summary>
    /// Names the tool that sends local changes to the host.
    /// </summary>
    internal const string PublishName = "index_publish";

    /// <summary>
    /// Leads model results that include data read from storage during a transfer.
    /// </summary>
    internal static readonly string DataNotice = ThirdPartyText.Notice("stored names, titles and descriptions in Epic Index");

    private const string NotAPlan =
        "That text is not a plan. A plan is the member plan of a result of " + PreviewName + ", passed unchanged.";

    private const string PlanChanged =
        "Either place changed since the preview, or somebody signed in again on this PC, so the plan no longer holds. " +
        "This call sent nothing. An earlier publish of this plan that stopped halfway is such a change.";

    private const string DamagedReceipt =
        "This plan was published before, and the receipt that is kept of it on this PC cannot be read. This call sent nothing.";

    private const string Declined = "The person declined the publish. Nothing was sent.";

    private const string CannotAsk =
        "This client cannot ask the person, and Epic sends nothing to the host without their yes. Nothing was sent.";

    private const string NotKept =
        "The receipt could not be kept on this PC. Do not repeat this plan: the host changed with this publish, so a repeat is refused.";

    /// <summary>
    /// Brings what is only on the host into the copy of an index on this PC, and answers with a receipt.
    /// </summary>
    /// <remarks>
    /// Every call is a new request with a new request ID. A repeat is safe without one: what this PC already holds is
    /// not fetched twice. An address of another form is refused before a permission is demanded.
    /// </remarks>
    /// <param name="address">Address of an index, or of one dossier to fetch only that dossier and its sources.</param>
    /// <param name="takeHost">For one dossier that changed in both places: save the version of the host as the next local revision. The local work stays readable as earlier revisions.</param>
    /// <param name="cancellationToken">Cancels the run. What it stored before stays.</param>
    /// <returns>The receipt as one block of JSON text: what was brought, what was already there and what was left, with the reason.</returns>
    [McpServerTool(Name = FetchName, Title = "Fetch an index from the host", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Brings what is only on the host into the copy of an index on this PC: folders, documents and the newest revision of each dossier where the host is ahead. Makes the copy when there is none. Writes nothing to the host and overwrites nothing local. Returns what was brought and what was left, with the reason. " + ThirdPartyText.ToolDescription)]
    public async partial ValueTask<CallToolResult> Fetch(string address, bool takeHost = false, CancellationToken cancellationToken = default)
    {
        var requestId = Guid.NewGuid();
        RequestReceipt receipt;
        if (TransferTarget.Read(address) is not { } target)
        {
            receipt = TransferReceipts.Refuse(TransferVocabulary.Fetch, requestId, RequestCode.InvalidTarget, TransferTarget.NoTarget);
        }
        else
        {
            receipt = await IndexToolEnvelope.Invocation.InvokeAsync(authorization, [IndexActions.Read, IndexActions.Write], writes: true,
                async () => await pairing.FetchAsync(target.Index, target.DossierId, takeHost, cancellationToken)) switch
            {
                ModuleResult<IndexTransfer>.Succeeded ran => TransferReceipts.Of(TransferVocabulary.Fetch, requestId, ran.Value),
                ModuleResult<IndexTransfer>.Failed failed => TransferReceipts.Refuse(TransferVocabulary.Fetch, requestId, failed.Failure, failed.Cause)
            };
        }

        return Answer(TransferVocabulary.Fetch, receipt, confirmed: false);
    }

    /// <summary>
    /// Says what a publish would send and what it would leave, and returns the plan that a publish takes.
    /// </summary>
    /// <remarks>
    /// The preview reads both places and writes in neither. It is no request and has no receipt: a refusal is the
    /// error result of a read, as <c>index_read</c> gives it.
    /// </remarks>
    /// <param name="address">Address of an index, or of one dossier to publish only that dossier and its sources.</param>
    /// <param name="publishMine">For one dossier that changed in both places: publish the local version as the next revision on the host. The version of the host stays readable there.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>One block of JSON text: the address, what would be sent, what would be left, one line that counts both, the plan when something would be sent, and the next step.</returns>
    [McpServerTool(Name = PreviewName, Title = "Preview a publish to the host", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Shows what index_publish would send to the host for an index or one dossier, and what it would leave and why. Changes nothing. Returns the plan that index_publish takes. Show the person what would be sent before you publish. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> Preview(string address, bool publishMine = false, CancellationToken cancellationToken = default) =>
        IndexToolEnvelope.Instance.RunAsync(authorization, [IndexActions.Read], writes: false, async () =>
        {
            TransferTarget target = TransferTarget.Read(address) ?? throw new IndexRuleException(TransferTarget.NoTarget, nameof(address));
            return ToolResults.Text(PublishPreviewText.Write(
                await pairing.PlanAsync(target.Index, target.DossierId, publishMine, cancellationToken)));
        });

    /// <summary>
    /// Sends what a plan names to the host, after the person said yes, and answers with a receipt.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The order of the steps is the body of this method, and a step that moves, moves here. It reads the plan. It
    /// demands the permissions to read and to write and checks that the installation allows a write to the host, which
    /// draws nothing from the budget of such writes. It refuses a workspace that this installation may not serve. It
    /// computes the plan again. When either place changed, it returns the receipt that is kept under the plan and asks
    /// nobody, and it refuses when none is kept. It asks the person once. After the yes it makes sure that the plan
    /// still holds, because either place can change while the question is open, and ends as before when it does not.
    /// Only then it sends, and each write to the host demands its permission and draws on its budget. A run that
    /// reached its end keeps its receipt under the plan.
    /// </para>
    /// <para>
    /// A completed publish changes the host, so the plan computed afterwards is another one. A plan that still holds
    /// although its receipt is kept says that the host does not have what was sent, as after its data was restored
    /// or removed. The receipt then says nothing about this host, and the plan is run as if none was kept.
    /// </para>
    /// <para>
    /// The request ID follows from the plan, so a repeat of the same plan carries the same ID. On the protocol
    /// revision that answers with an input-required result this method runs twice: the first run ends at the question
    /// and the second run, with the answer, passes the same steps and asks the same text.
    /// </para>
    /// </remarks>
    /// <param name="plan">The plan from index_publish_preview.</param>
    /// <param name="requestContext">The request, which carries what the client can do and the person's answer.</param>
    /// <param name="cancellationToken">Cancels the run. What it sent before stays.</param>
    /// <returns>The receipt as one block of JSON text: what was sent, what was already there and what was left, or why nothing was sent.</returns>
    [McpServerTool(Name = PublishName, Title = "Publish an index to the host", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sends local changes of an index to the host, where everyone who signs in there reads them. Takes the plan of index_publish_preview and sends exactly that. Epic asks the person once before it sends anything. Refused when either place changed since the preview. Returns what was sent, what was already there and what was left. " + ThirdPartyText.ToolDescription)]
    public async partial ValueTask<CallToolResult> Publish(string plan, RequestContext<CallToolRequestParams> requestContext,
        CancellationToken cancellationToken = default)
    {
        // The plan. Two spellings of one plan are one plan, so the request ID and the kept receipt go by its one form.
        PublishPlanReference? reference = PublishPlanText.Read(plan);
        string text = reference is null ? plan ?? "" : PublishPlanText.Write(reference with { Digest = reference.Digest.ToUpperInvariant() });
        Guid requestId = TransferReceipts.PublishRequestId(text);
        if (reference is null)
        {
            return Answer(TransferVocabulary.Publish, TransferReceipts.Refuse(TransferVocabulary.Publish, requestId, RequestCode.InvalidInput, NotAPlan,
                field: nameof(plan), next: "Run " + PreviewName + " and pass the plan it returns."), confirmed: false);
        }

        string keptUnder = PublishPlanText.KeptUnder(text, storages.HostAddress);
        bool confirmed = false;
        RequestReceipt receipt = await IndexToolEnvelope.Invocation.InvokeAsync(authorization, PublishSteps.Actions, writes: true, async () =>
        {
            // The permission. A caller who may not write, or not to the host, is refused before a kept receipt is read and
            // before the person is asked. The check draws nothing: the budget is drawn for each write, after the yes.
            var steps = new PublishSteps(pairing, authorization);
            steps.RequireShare();

            // The index. Receipts are kept by the plan and the host, so nothing in their table knows the operator's
            // workspace limit. The local catalog knows it: it refuses a workspace outside the limit, and an index that this
            // PC does not hold, as it does for every other Index tool. It reads nothing of what the index holds.
            await indexAccess.RequireIndexAsync(reference.Index.WorkspaceId, reference.Index.ShortKey, cancellationToken);

            // Observe the receipt before the first validation. A client that brings the answer along can send this
            // plan without a further read of the two places. Neither path may delete a receipt stored during validation.
            IndexPublishReceipt? earlier = receipts is null ? null : await receipts.FindAsync(keptUnder, cancellationToken);
            if (await steps.FindPlanAsync(reference, cancellationToken) is not { } current)
            {
                return await ChangedAsync(requestId, keptUnder, cancellationToken);
            }

            if (current.WouldSend.Count == 0)
            {
                // A preview hands out no plan for this. Nothing would be sent, so nobody is asked and the pairing is not run.
                return TransferReceipts.Of(TransferVocabulary.Publish, requestId, new(current.Index, current.DossierId, current.WouldLeave));
            }

            // The person's yes. Nothing above wrote anything, and nothing is sent below without it.
            steps.RequireBudget();
            switch (await PersonConfirmation.AskAsync(requestContext, PublishQuestion.Of(current), cancellationToken))
            {
                case PersonAnswer.Yes:
                    confirmed = true;
                    break;
                case PersonAnswer.No:
                    return TransferReceipts.Refuse(TransferVocabulary.Publish, requestId, RequestCode.Declined, Declined,
                        next: "Do not publish this again unless the person asks for it.");
                default:
                    return TransferReceipts.Refuse(TransferVocabulary.Publish, requestId, RequestCode.CannotAsk, CannotAsk,
                        next: "The person can publish from the Index view of Epic, which asks them itself.");
            }

            // The plan after the yes. The person agreed to what the question named, and that is sent or nothing is.
            if (await steps.PlanAfterTheYesAsync(current, reference, requestContext, cancellationToken) is not { } agreed)
            {
                return await ChangedAsync(requestId, keptUnder, cancellationToken);
            }

            // The run. A receipt that is kept although the plan holds is of a publish that the host no longer has, and it must
            // not answer for this one. Each write to the host demands its permission first, which draws on the budget of
            // such writes.
            if (receipts is not null && earlier is not null)
            {
                await receipts.ForgetAsync(keptUnder, earlier.Revision, cancellationToken);
            }

            IndexTransfer transfer = await SendAsync(steps, agreed, requestId, cancellationToken);
            RequestReceipt sent = TransferReceipts.Of(TransferVocabulary.Publish, requestId, transfer);
            return transfer.Stopped is null && !transfer.FellShort ? await KeepAsync(keptUnder, sent) : sent;
        }) switch
        {
            ModuleResult<RequestReceipt>.Succeeded decided => decided.Value,
            ModuleResult<RequestReceipt>.Failed failed => TransferReceipts.Refuse(TransferVocabulary.Publish, requestId, failed.Failure, failed.Cause)
        };
        return Answer(TransferVocabulary.Publish, receipt, confirmed);
    }

    // A caller who gives up halfway gets no receipt, and what was sent stays on the host. So the log says that this publish
    // ran and that its end is not known, before the cancellation goes on.
    private async Task<IndexTransfer> SendAsync(PublishSteps steps, PublishPlan plan, Guid requestId, CancellationToken cancellationToken)
    {
        try
        {
            return await steps.SendAsync(plan, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Record(TransferVocabulary.Publish, requestId, RequestOutcome.Unknown, RequestCode.OutcomeUnknown, confirmed: true);
            throw;
        }
    }

    // The last two steps of every fetch and publish: the log line, and the receipt as the result of the tool.
    private CallToolResult Answer(TransferVocabulary words, RequestReceipt receipt, bool confirmed)
    {
        Record(words, receipt.RequestId, receipt.Outcome, receipt.Code, confirmed);
        return ToolResults.Receipt(receipt, DataNotice);
    }

    // The record names a fixed type, an ID and fixed names, so the log line holds no text that a client sent.
    private void Record(TransferVocabulary words, Guid requestId, RequestOutcome outcome, RequestCode? code, bool confirmed) =>
        recorder.Record(new(words.Type, TransferVocabulary.Version, requestId, outcome, code, RequestDoor.ModelTool, confirmed, Fingerprint: null));

    // Answers a plan that no longer holds. The publish of the plan is itself such a change: when it completed, in an
    // earlier call or in one that ran beside this one, its receipt is answered. The receipt is looked up now and not
    // before the plan is computed, so a publish that completes in between is found.
    private async ValueTask<RequestReceipt> ChangedAsync(Guid requestId, string keptUnder, CancellationToken cancellationToken)
    {
        if (receipts is null || await receipts.FindAsync(keptUnder, cancellationToken) is not { } kept)
        {
            return TransferReceipts.Refuse(TransferVocabulary.Publish, requestId, RequestCode.HeadChanged, PlanChanged,
                next: "Run " + PreviewName + " again and show the person what would be sent now.", member: PairingRefusals.Plan);
        }

        try
        {
            return TransferReceipts.Repeat(requestId, RequestMade.Read(kept.Text));
        }
        catch (JsonException damaged)
        {
            // The publish completed, and only its receipt is lost. Waiting does not bring it back, and a preview tells what
            // the host holds.
            return TransferReceipts.Refuse(TransferVocabulary.Publish, requestId, RequestCode.StorageUnavailable, DamagedReceipt,
                next: "Run " + PreviewName + " to see whether anything is left to send.") with
            {
                Retry = RequestRetry.Refresh,
                Cause = damaged
            };
        }
    }

    // Keeps the receipt of a run that reached its end. Two calls can run one plan side by side: each then sends a part
    // or finds it there, and the first one to get here keeps its receipt. A plan is one request, so both answer what
    // that receipt names, as every later repeat does. The outcome stays the one of this call.
    // The host holds what was sent whether or not this write works, so a failure here does not turn the receipt into a
    // refusal: it says that a repeat will not find it. A caller who gave up in this last step is the one whose repeat
    // needs the receipt, so the write is not cancelled with the call.
    private async ValueTask<RequestReceipt> KeepAsync(string keptUnder, RequestReceipt sent)
    {
        try
        {
            if (receipts is not null)
            {
                RequestMade made = ReadKept(await receipts.KeepAsync(keptUnder, new RequestMade(sent.Effects, sent.Difference ?? "").ToJson(),
                    CancellationToken.None));
                return sent with { Effects = made.Effects, Difference = made.Difference };
            }
        }
        catch (IndexStorageException)
        {
            // The receipt below says that nothing was kept.
        }

        return sent with { Next = sent.Next is null ? NotKept : $"{sent.Next} {NotKept}" };
    }

    // A kept receipt that cannot be read is invalid data of the storage on this PC, and is reported as such.
    private static RequestMade ReadKept(string kept)
    {
        try
        {
            return RequestMade.Read(kept);
        }
        catch (JsonException error)
        {
            throw new IndexStorageException(DamagedReceipt, error);
        }
    }
}
