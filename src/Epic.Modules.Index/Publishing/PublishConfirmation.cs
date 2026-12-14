using Epic.Index;
using Epic.Index.Pairing;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Translates the client answer and its timing. Only the view can supply a dialog continuation.
/// </summary>
internal sealed class PublishConfirmation(RequestContext<CallToolRequestParams> request, bool dialogConfirmed = false)
    : IPublishConfirmation
{
    /// <summary>
    /// Keeps the confirmation for the request log even when a later validation refuses the write.
    /// </summary>
    internal bool Approved { get; private set; }

    /// <inheritdoc />
    public async ValueTask<PublishDecision> AskAsync(PublishPlan plan, CancellationToken cancellationToken)
    {
        PersonAnswer answer = await PersonConfirmation.AskAsync(request, PublishQuestion.Of(plan), cancellationToken);
        PublishDecision decision = answer switch
        {
            PersonAnswer.No => PublishDecision.Declined,
            PersonAnswer.CannotAsk when dialogConfirmed => PublishDecision.ApprovedBeforeComparison,
            PersonAnswer.Yes when request.Params?.InputResponses?.ContainsKey(PersonConfirmation.InputKey) == true
                => PublishDecision.ApprovedBeforeComparison,
            PersonAnswer.Yes => PublishDecision.Approved,
            _ => PublishDecision.Unavailable
        };
        Approved = decision is PublishDecision.Approved or PublishDecision.ApprovedBeforeComparison;
        return decision;
    }
}
