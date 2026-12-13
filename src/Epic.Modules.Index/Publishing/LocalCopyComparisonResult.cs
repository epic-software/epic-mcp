using System.ComponentModel;
using Epic.Modules.Index.Pairing;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Declares what the comparison of a local copy returns: how an index on this PC stands against the host, and what a
/// publish would send and leave.
/// </summary>
/// <remarks>
/// When this PC does not hold the index there is nothing to publish: the comparison is still returned, so the view
/// can offer to make the copy, and the plan is null with nothing to send and nothing to leave.
/// </remarks>
/// <param name="Index">The index that was compared.</param>
/// <param name="DossierId">The one dossier that was compared.</param>
/// <param name="OnThisPc">Whether this PC holds the index.</param>
/// <param name="OnTheHost">Whether the host holds the index.</param>
/// <param name="WorkspaceOnThisPc">Whether this PC has the workspace.</param>
/// <param name="WorkspaceOnTheHost">Whether the host has the workspace.</param>
/// <param name="Things">Each thing in scope with its state.</param>
/// <param name="Plan">The plan that a publish takes.</param>
/// <param name="WouldSend">What a publish would send.</param>
/// <param name="WouldLeave">What a publish would leave.</param>
internal sealed record LocalCopyComparisonResult(
    [property: Description("The index that was compared.")] LocalCopyIndex Index,
    [property: Description("ID of the one dossier that was compared with its sources; null when the whole index was compared.")] Guid? DossierId,
    [property: Description("True when the storage on this PC holds the index.")] bool OnThisPc,
    [property: Description("True when the host holds the index.")] bool OnTheHost,
    [property: Description("True when this PC has a workspace with that ID, which a local copy needs.")] bool WorkspaceOnThisPc,
    [property: Description("True when the host has a workspace with that ID, which a publish needs.")] bool WorkspaceOnTheHost,
    [property: Description("The index, its folders, its documents and its dossiers in scope, each with its state.")] IReadOnlyList<LocalCopyThing> Things,
    [property: Description("The plan to pass to index_local_copy_publish; null when this PC does not hold the index or nothing would be sent.")] string? Plan,
    [property: Description("What a publish would send, in the order it would send it; empty when nothing would be sent.")] IReadOnlyList<LocalCopyStep> WouldSend,
    [property: Description("What differs and a publish would leave, each with the reason; empty when nothing would be left.")] IReadOnlyList<LocalCopyStep> WouldLeave)
{
    /// <summary>
    /// Projects the comparison of an index that this PC does not hold, or of a dossier that it does not hold.
    /// </summary>
    /// <param name="comparison">The comparison.</param>
    /// <returns>The comparison without a plan.</returns>
    internal static LocalCopyComparisonResult From(IndexComparison comparison) => From(comparison, null, [], []);

    /// <summary>
    /// Projects the comparison that a plan was computed from, with the plan.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The comparison with what a publish would send and leave. The text of the plan is left out when nothing would be sent.</returns>
    internal static LocalCopyComparisonResult From(PublishPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return From(plan.Comparison, plan.WouldSend.Count > 0 ? plan.Text : null, plan.WouldSend, plan.WouldLeave);
    }

    private static LocalCopyComparisonResult From(IndexComparison comparison, string? plan, IReadOnlyList<TransferStep> send,
        IReadOnlyList<TransferStep> leave)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        return new(LocalCopyIndex.From(comparison.Index), comparison.DossierId, comparison.OnThisPc, comparison.OnTheHost,
            comparison.WorkspaceOnThisPc, comparison.WorkspaceOnTheHost, [.. comparison.Things.Select(LocalCopyThing.From)], plan,
            [.. send.Select(LocalCopyStep.From)], [.. leave.Select(LocalCopyStep.From)]);
    }
}
