namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// The members of a receipt that a remote service reads. The receipt is the one the host's pipeline wrote; members
/// that are not read here, such as <c>retry</c> and <c>next</c>, are left out.
/// </summary>
/// <param name="Type">Name of the request type, as the request gave it.</param>
/// <param name="Version">Version of the contract, as the request gave it.</param>
/// <param name="RequestId">ID of the request the receipt answers.</param>
/// <param name="Outcome">What the request settled, such as <c>applied</c> or <c>rejected</c>.</param>
/// <param name="Effects">What the request made or changed, or <see langword="null"/> for a refusal.</param>
/// <param name="Code">The reason of a refusal, such as <c>head_changed</c>, or <see langword="null"/>.</param>
/// <param name="Message">The reason of a refusal in words, or <see langword="null"/>.</param>
internal sealed record DesignerHostReceipt(string Type, int Version, Guid RequestId, string Outcome, DesignerHostEffect[]? Effects = null,
    string? Code = null, string? Message = null)
{
    /// <summary>
    /// The outcome of a request that the host committed now.
    /// </summary>
    internal const string Applied = "applied";

    /// <summary>
    /// The outcome of a repeat of a request that the host committed before.
    /// </summary>
    internal const string AlreadyApplied = "already_applied";

    /// <summary>
    /// The outcome of a request that may or may not have committed.
    /// </summary>
    internal const string Unknown = "unknown";

    /// <summary>
    /// Gets whether the host committed the request, by this send or an earlier one.
    /// </summary>
    internal bool Committed => Outcome is Applied or AlreadyApplied;
}
