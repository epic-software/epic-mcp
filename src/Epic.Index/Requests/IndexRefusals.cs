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
    /// Runs the operation of a request, and answers a value that breaks a rule with the field of the contract that holds it.
    /// </summary>
    /// <remarks>
    /// A rule belongs to the domain and names the member that broke it as the domain calls it. Only the request type
    /// knows which of its fields that member is, so it gives the table, and nothing is read from the words of the
    /// rule. A member that the table does not hold is no field of the input. Its failure leaves this method, and the
    /// classifier of the module reports it without a field.
    /// </remarks>
    /// <param name="fields">The field of the input for each member that a rule can name.</param>
    /// <param name="run">Runs the operation.</param>
    /// <returns>What the operation answered, or the refusal with the field.</returns>
    internal static RequestResult ByField(IReadOnlyDictionary<string, string> fields, Func<RequestResult> run)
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
    }
}
