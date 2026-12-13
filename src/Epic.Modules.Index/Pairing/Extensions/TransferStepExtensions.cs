namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Gives a step of a fetch or a publish the fate it came to.
/// </summary>
internal static class TransferStepExtensions
{
    /// <summary>
    /// Gives a step the fate of a thing that was left.
    /// </summary>
    /// <param name="step">The step as it was planned.</param>
    /// <param name="reason">Why it was left, in one sentence.</param>
    /// <returns>The step as left. It names no revision, because none was stored.</returns>
    internal static TransferStep Left(this TransferStep step, string reason) =>
        step with { Fate = TransferFate.Left, Reason = reason, Revision = null };

    /// <summary>
    /// Gives a step the fate of a thing that was sent and whose answer was lost.
    /// </summary>
    /// <param name="step">The step as it was planned.</param>
    /// <param name="reason">What is not known and how to find it out, in one sentence.</param>
    /// <returns>The step as unconfirmed. It names no revision, because nobody knows whether it was stored.</returns>
    internal static TransferStep Unconfirmed(this TransferStep step, string reason) =>
        step with { Fate = TransferFate.Unconfirmed, Reason = reason, Revision = null };

    /// <summary>
    /// Gives a step the fate of a thing that the place it was going to already held.
    /// </summary>
    /// <param name="step">The step as it was planned.</param>
    /// <returns>The step as already there.</returns>
    internal static TransferStep AlreadyThere(this TransferStep step) => step with { Fate = TransferFate.AlreadyThere };
}
