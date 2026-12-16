using Epic.Designer.Contracts;

namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// Turns a refused receipt of the host back into the failure that the local Designer service would have thrown.
/// </summary>
/// <remarks>
/// This is the inverse of <c>DesignerRefusals.Of</c> in <c>Epic.Designer</c>, which turns a failure of a service
/// into a refusal: a conflict becomes <c>head_changed</c>, a missing thing <c>not_found</c>, a validation
/// <c>rule_violated</c>, a storage failure <c>storage_unavailable</c> or, after the commit was tried,
/// <c>outcome_unknown</c>. The codes that the pipeline decides before the service runs are mapped to the failure that
/// says the same to a caller. The message of the host is kept.
/// </remarks>
internal static class DesignerReceiptRefusals
{
    /// <summary>
    /// Builds the failure of a receipt that the host did not commit.
    /// </summary>
    /// <param name="receipt">The receipt, whose outcome is no success.</param>
    /// <returns>The failure to throw.</returns>
    internal static Exception Of(DesignerHostReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        string message = string.IsNullOrWhiteSpace(receipt.Message) ? "The host refused the change." : receipt.Message;
        if (receipt.Outcome == DesignerHostReceipt.Unknown)
        {
            return new DesignerStorageException(message, outcomeUnknown: true);
        }

        return receipt.Code switch
        {
            "head_changed" or "already_exists" or "request_id_reused" => new DesignerConflictException(message),
            "not_found" => new DesignerNotFoundException(message),
            "rule_violated" or "invalid_input" or "invalid_target" or "invalid_arguments" or "unknown_type" or "unsupported_version"
                or "contract_retired" or "not_allowed" or "declined" or "cannot_ask" => new DesignerValidationException(message),
            "outcome_unknown" => new DesignerStorageException(message, outcomeUnknown: true),
            "storage_unavailable" or "budget_spent" => new DesignerStorageException(message, outcomeUnknown: false),
            // A code this build does not know comes from a newer host. Nothing says that the request was committed.
            _ => new DesignerStorageException(message, outcomeUnknown: false)
        };
    }
}
