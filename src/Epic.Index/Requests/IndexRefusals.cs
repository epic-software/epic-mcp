using Epic.Index.Domain;
using Epic.Requests;

namespace Epic.Index.Requests;

/// <summary>
/// Builds the refusals that the request types of Index share.
/// </summary>
internal static class IndexRefusals
{
    /// <summary>
    /// Refuses a request whose ID is kept for a request with other content.
    /// </summary>
    /// <param name="outcome">What the refusal settles about the write of this request type.</param>
    /// <returns>The refusal.</returns>
    internal static RequestResult.Refused RequestIdReused(RequestOutcome outcome) =>
        new(RequestCode.RequestIdReused, "This request ID was already used for a different request.")
        {
            Outcome = outcome,
            Next = "Send a changed request with a new requestId. Reuse a requestId only to repeat the identical request."
        };

    /// <summary>
    /// Runs the operation of a request, and answers the two failures that a request type can say more about than the
    /// classifier of the module: a value that breaks a rule, and a kept receipt that is damaged.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A rule belongs to the domain and names the member that broke it as the domain calls it. Only the request type
    /// knows which of its fields that member is, so it gives the table, and nothing is read from the words of the
    /// rule. A member that the table does not hold is no field of the input. Its failure leaves this method, and the
    /// classifier of the module reports it without a field.
    /// </para>
    /// <para>
    /// A damaged receipt is invalid data of the store, and for invalid data the advice of the code is to wait. The
    /// request is committed, so another send of it never gets a better answer. The caller reads what the index holds and
    /// goes on from there.
    /// </para>
    /// </remarks>
    /// <param name="fields">The field of the input for each member that a rule can name.</param>
    /// <param name="run">Runs the operation.</param>
    /// <returns>What the operation answered, or the refusal.</returns>
    internal static RequestResult Answer(IReadOnlyDictionary<string, string> fields, Func<RequestResult> run)
    {
        try
        {
            return run();
        }
        catch (IndexRuleException broken) when (broken.Member is { } member && fields.TryGetValue(member, out string? field))
        {
            return new RequestResult.Refused(RequestCode.RuleViolated, broken.Message)
            {
                Field = $"{RequestEnvelope.Names.Input}.{field}",
                Next = "Read the rule of that field in the contract, correct the field and send the request again."
            };
        }
        catch (IndexKeptReceiptException damaged)
        {
            return new RequestResult.Refused(RequestCode.StorageUnavailable, damaged.Message)
            {
                Retry = RequestRetry.Refresh,
                Next = "Read the index to see what the request stored. Send a new request only for what is missing there.",
                Cause = damaged
            };
        }
    }
}
