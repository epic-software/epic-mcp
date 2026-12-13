using System.ComponentModel;
using Epic.Modules.Index.Pairing;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Declares what a fetch and a publish from the Epic view return: every thing of the run and what happened to it, or
/// the question that the person must answer first.
/// </summary>
/// <remarks>
/// A run that stopped before its end is a result and not a failure: the view shows what was stored, what was left and
/// what stopped the run. A publish that waits for the person's yes stored nothing and carries the question.
/// </remarks>
/// <param name="Index">The index the run was for.</param>
/// <param name="DossierId">The one dossier the run was for.</param>
/// <param name="Steps">Every thing in scope that differed, in the order of the run.</param>
/// <param name="Complete">Whether the run reached its end.</param>
/// <param name="Stopped">What stopped the run.</param>
/// <param name="RequiresConfirmation">Whether nothing was sent because the person must say yes first.</param>
/// <param name="Question">The question to show the person.</param>
internal sealed record LocalCopyTransferResult(
    [property: Description("The index the run was for.")] LocalCopyIndex Index,
    [property: Description("ID of the one dossier the run was for; null when it was for the whole index.")] Guid? DossierId,
    [property: Description("Every thing in scope that differed, in the order of the run, with what happened to it. Empty while a publish waits for the person's yes.")] IReadOnlyList<LocalCopyStep> Steps,
    [property: Description("True when the run was not stopped. False when it stopped before its end, and while a publish waits for the person's yes.")] bool Complete,
    [property: Description("The message of what stopped the run before its end; null when it was not stopped. What the run stored before stays.")] string? Stopped,
    [property: Description("True when nothing was sent because the person must say yes first and this client cannot ask them. Show the question and call again with confirmed true only after they agreed. Always false for a fetch.")] bool RequiresConfirmation,
    [property: Description("The question to show the person while requiresConfirmation is true; otherwise null.")] string? Question)
{
    /// <summary>
    /// Projects a run.
    /// </summary>
    /// <param name="transfer">What the run reports.</param>
    /// <param name="stopped">The message of what stopped the run, or <see langword="null"/> when it reached its end.</param>
    /// <returns>The run as the view reads it.</returns>
    internal static LocalCopyTransferResult From(IndexTransfer transfer, string? stopped)
    {
        ArgumentNullException.ThrowIfNull(transfer);
        return new(LocalCopyIndex.From(transfer.Index), transfer.DossierId, [.. transfer.Steps.Select(LocalCopyStep.From)], stopped is null, stopped,
            RequiresConfirmation: false, Question: null);
    }

    /// <summary>
    /// Answers a publish that waits for the person's yes.
    /// </summary>
    /// <param name="plan">The plan that the publish would run.</param>
    /// <param name="question">The question the person must answer.</param>
    /// <returns>A result without steps that carries the question.</returns>
    internal static LocalCopyTransferResult Pending(PublishPlan plan, string question)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new(LocalCopyIndex.From(plan.Index), plan.DossierId, [], Complete: false, Stopped: null, RequiresConfirmation: true, Question: question);
    }
}
