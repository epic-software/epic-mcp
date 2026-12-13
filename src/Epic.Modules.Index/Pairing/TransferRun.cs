using Epic.Index;
using Epic.Index.Domain;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Keeps the course of one fetch or one publish: what each step came to, what was left and what depends on it, and
/// what stopped the run.
/// </summary>
/// <remarks>
/// <para>
/// A storage that refuses one step, because a rule, a conflict or a missing thing stands in its way, leaves that
/// thing, and the run goes on. What depends on a thing that was left is left too: everything after an index, the
/// documents of a folder, and a dossier that names a document as a source.
/// </para>
/// <para>
/// A storage that fails, throttles or refuses the person stops the run. The steps that remain are left, and the
/// failure is kept in <see cref="Stopped"/> and not thrown, so that what was stored before is reported with it.
/// Nothing is undone. Cancellation is thrown.
/// </para>
/// <para>
/// A storage that does not know whether it stored the last thing stops the run as well. That thing is neither stored nor
/// left as far as anybody knows, so it is reported as <see cref="TransferFate.Unconfirmed"/>.
/// </para>
/// <para>
/// One instance serves one run and is not safe for concurrent use.
/// </para>
/// </remarks>
/// <param name="indexLeft">Why what follows is left when the index itself was left.</param>
/// <param name="cancellationToken">Cancels the run between two steps.</param>
internal sealed class TransferRun(string indexLeft, CancellationToken cancellationToken)
{
    private readonly List<TransferStep> _steps = [];
    private readonly HashSet<string> _leftFolders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _leftDocuments = new(StringComparer.Ordinal);
    private bool _indexLeft;

    /// <summary>
    /// Gets the failure that stopped the run, or <see langword="null"/> while it goes on.
    /// </summary>
    internal Exception? Stopped { get; private set; }

    /// <summary>
    /// Gets what each step came to, in the order of the run.
    /// </summary>
    internal IReadOnlyList<TransferStep> Steps => _steps;

    /// <summary>
    /// Gets whether a step that the run set out to do was refused.
    /// </summary>
    internal bool FellShort { get; private set; }

    /// <summary>
    /// Gets whether a thing was left because it is not as it was compared.
    /// </summary>
    internal bool ComparisonPassed { get; private set; }

    /// <summary>
    /// Tells whether a failure is a storage that refuses one thing: a rule, a conflict or a thing that is missing.
    /// </summary>
    /// <param name="failure">The failure of a step.</param>
    /// <returns><see langword="true"/> when the thing is left and the run goes on.</returns>
    internal static bool IsRefusalOfOneStep(Exception failure) =>
        failure is IndexRuleException or IndexConflictException or IndexNotFoundException;

    /// <summary>
    /// Tells whether a failure is a storage that cannot go on: it failed, it throttled, it does not know whether it
    /// stored, or it refused the person.
    /// </summary>
    /// <param name="failure">The failure of a step.</param>
    /// <returns><see langword="true"/> when the run stops.</returns>
    internal static bool IsFailureOfTheStorage(Exception failure) => failure is IndexStorageException or IndexAccessDeniedException;

    /// <summary>
    /// Notes a document that the comparison left, so that a dossier that names it as a source is left too.
    /// </summary>
    /// <param name="documentId">The ID of the document.</param>
    /// <param name="fileName">Its filename, which the reason of the dossier gives.</param>
    internal void LeaveDocument(string documentId, string fileName) => _leftDocuments.TryAdd(documentId, fileName);

    /// <summary>
    /// Names the sources of a dossier that were left, by the comparison or in this run.
    /// </summary>
    /// <param name="sourceIds">The IDs of the documents that the dossier names as sources.</param>
    /// <returns>The filenames of the sources that were left; empty when none was.</returns>
    internal IReadOnlyList<string> LeftAmong(IEnumerable<string> sourceIds) =>
        [.. sourceIds.Where(_leftDocuments.ContainsKey).Select(id => _leftDocuments[id])];

    /// <summary>
    /// Asks leave for one write to the host. A refusal stops the run.
    /// </summary>
    /// <param name="beforeHostWrite">Demands the permission for the write and draws on its budget; throws when either refuses.</param>
    /// <returns><see langword="true"/> when the write may be sent.</returns>
    internal bool MayWriteToHost(Action beforeHostWrite)
    {
        try
        {
            beforeHostWrite();
            return true;
        }
#pragma warning disable CA1031 // Whatever refuses the write stops the run and is reported with what was sent before it.
        catch (Exception refusal) when (refusal is not OperationCanceledException)
#pragma warning restore CA1031
        {
            Stopped = refusal;
            return false;
        }
    }

    /// <summary>
    /// Stops the run after a step that stored its thing in the place it was going to and then failed.
    /// </summary>
    /// <param name="failure">What failed.</param>
    internal void Stop(Exception failure) => Stopped ??= failure;

    /// <summary>
    /// Leaves a thing that the run set out to carry over.
    /// </summary>
    /// <param name="step">The step as it was planned.</param>
    /// <param name="reason">Why the thing is left, in one sentence.</param>
    /// <param name="comparisonPassed">Whether it is left because it is not as it was compared, so that a new comparison helps.</param>
    /// <returns>The step as it was left.</returns>
    internal TransferStep FallShort(TransferStep step, string reason, bool comparisonPassed = false)
    {
        FellShort = true;
        ComparisonPassed |= comparisonPassed;
        return step.Left(reason);
    }

    /// <summary>
    /// Carries out one step and keeps what it came to.
    /// </summary>
    /// <param name="step">The step as it was planned.</param>
    /// <param name="folder">For a document, the name of its folder; otherwise <see langword="null"/>.</param>
    /// <param name="carryOut">Stores the thing and returns the step with its fate.</param>
    /// <returns>A task that completes when the step is kept.</returns>
    /// <exception cref="OperationCanceledException">The run was cancelled. What it stored before stays.</exception>
    internal async Task StepAsync(TransferStep step, string? folder, Func<Task<TransferStep>> carryOut)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TransferStep outcome = await OutcomeAsync(step, folder, carryOut);
        if (outcome.Fate == TransferFate.Left)
        {
            Remember(outcome);
        }

        _steps.Add(outcome);
    }

    private async Task<TransferStep> OutcomeAsync(TransferStep step, string? folder, Func<Task<TransferStep>> carryOut)
    {
        if (Stopped is not null)
        {
            return step.Left(PairingTexts.RunStopped);
        }

        if (_indexLeft)
        {
            return step.Left(indexLeft);
        }

        if (folder is not null && _leftFolders.Contains(IndexNameKey.Write(folder)))
        {
            return step.Left(PairingTexts.FolderLeft(folder));
        }

        try
        {
            return await carryOut();
        }
        catch (Exception refusal) when (IsRefusalOfOneStep(refusal))
        {
            return FallShort(step, refusal.Message);
        }
        catch (IndexCommitUnknownException lost)
        {
            Stopped = lost;
            return step.Unconfirmed(PairingTexts.AnswerLost);
        }
        catch (Exception failure) when (IsFailureOfTheStorage(failure))
        {
            Stopped = failure;
            return step.Left(failure.Message);
        }
    }

    // What depends on a thing that was left is found through these.
    private void Remember(TransferStep left)
    {
        switch (left.Kind)
        {
            case PairedKind.Index:
                _indexLeft = true;
                break;
            case PairedKind.Folder:
                _leftFolders.Add(IndexNameKey.Write(left.Name));
                break;
            case PairedKind.Document:
                _leftDocuments.TryAdd(left.Id, left.Name);
                break;
            default:
                break;
        }
    }
}
