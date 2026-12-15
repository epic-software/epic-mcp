using Epic.Index.Domain;

namespace Epic.Index.Pairing;

/// <summary>
/// Runs one publish: sends to the host what a plan names, in the order of the plan.
/// </summary>
/// <remarks>
/// <para>
/// The order is the index, the folders, the documents and the dossiers, because a host checks a dossier revision
/// against its sources. A dossier sends its newest revision only: the revisions that were saved locally on the way
/// are the person's own drafts, and the host gets one revision that follows its own newest one.
/// </para>
/// <para>
/// The title and the description of the index and of each document are those that the plan holds, which its digest
/// covers. They can change here after the person saw the plan, and what changed is not sent under it.
/// </para>
/// <para>
/// Each step is safe to repeat. An index or a folder that exists is not made again, and a document that is there
/// under its ID with the same content answers as already there. Leave is asked before each write to the host, after
/// everything that the step reads on this PC, so a step that cannot be sent draws on no budget.
/// </para>
/// <para>
/// One instance serves one run.
/// </para>
/// </remarks>
/// <param name="local">
/// This PC, which a publish reads. It writes there only the revision that a publish of the person's own version made on
/// the host.
/// </param>
/// <param name="host">The host, where a publish writes.</param>
/// <param name="plan">The plan to carry out.</param>
/// <param name="beforeHostWrite">Called before each write to the host; throws when the write is not allowed.</param>
/// <param name="cancellationToken">Cancels the run. What it stored before stays.</param>
internal sealed class IndexPublish(IPairedPlace local, IPairedPlace host, PublishPlan plan, Action beforeHostWrite,
    CancellationToken cancellationToken)
{
    private readonly TransferRun _run = new(PairingTexts.IndexNotMadeOnTheHost, cancellationToken);

    private Guid Workspace => plan.Index.WorkspaceId;

    private string Key => plan.Index.ShortKey;

    /// <summary>
    /// Carries out the publish.
    /// </summary>
    /// <returns>What became of each step of the plan, in the order of the run, and then what the plan left.</returns>
    /// <exception cref="IndexRuleException">The host does not offer an operation that the plan needs. Nothing was sent.</exception>
    /// <exception cref="IndexStorageException">The host could not be asked what it offers. Nothing was sent.</exception>
    /// <exception cref="OperationCanceledException">The run was cancelled.</exception>
    internal async Task<IndexTransfer> RunAsync()
    {
        // The plan asked this too. A host can have changed since, and here the question comes before the first leave.
        await NeededOperations.RequireAsync(host, NeededOperations.OfPublish(plan.WouldSend), cancellationToken);
        Dictionary<(PairedKind Kind, string Id), PairedThing> things = [];
        foreach (PairedThing thing in plan.Comparison.Things)
        {
            things.TryAdd((thing.Kind, thing.Id), thing);
        }

        foreach (TransferStep step in plan.WouldSend)
        {
            PairedThing? thing = things.GetValueOrDefault((step.Kind, step.Id));
            string? folder = step.Kind == PairedKind.Document ? thing?.Folder ?? "" : null;
            await _run.StepAsync(step, folder, () => step.Kind switch
            {
                PairedKind.Index => SendIndexAsync(step, thing?.Details),
                PairedKind.Folder => SendFolderAsync(step),
                PairedKind.Document => SendDocumentAsync(step, folder ?? "", thing?.Details, thing?.DocumentDigest),
                _ => SendDossierAsync(step, thing)
            });
        }

        return new(plan.Index, plan.DossierId, [.. _run.Steps, .. plan.WouldLeave], _run.Stopped)
        {
            FellShort = _run.FellShort,
            ComparisonPassed = _run.ComparisonPassed
        };
    }

    private async Task<TransferStep> SendIndexAsync(TransferStep step, ThingDetails? details)
    {
        if (!_run.MayWriteToHost(beforeHostWrite))
        {
            return step.Left(PairingTexts.RunStopped);
        }

        try
        {
            await host.CreateIndexAsync(Workspace, Key, details?.Title ?? step.Name, details?.Description ?? "", cancellationToken);
            return step;
        }
        catch (IndexConflictException)
        {
            // The key is in use: the index was made on the host since the comparison.
            return step.AlreadyThere();
        }
    }

    private async Task<TransferStep> SendFolderAsync(TransferStep step)
    {
        if (!_run.MayWriteToHost(beforeHostWrite))
        {
            return step.Left(PairingTexts.RunStopped);
        }

        try
        {
            await host.CreateFolderAsync(Workspace, Key, step.Name, cancellationToken);
            return step;
        }
        catch (IndexConflictException)
        {
            // The name is in use: the folder is there.
            return step.AlreadyThere();
        }
    }

    // The bytes as they were uploaded, under the ID the document has here, so that a dossier names it there as it does here.
    private async Task<TransferStep> SendDocumentAsync(TransferStep step, string folder, ThingDetails? details, string? approvedDigest)
    {
        byte[] bytes;
        try
        {
            bytes = await local.ReadOriginalAsync(Workspace, Key, step.Id, cancellationToken);
        }
        catch (IndexNotFoundException)
        {
            return Changed(step);
        }

        if (approvedDigest is null || !string.Equals(approvedDigest, IndexRequestFingerprint.Digest(bytes), StringComparison.Ordinal))
        {
            return Changed(step);
        }

        if (!_run.MayWriteToHost(beforeHostWrite))
        {
            return step.Left(PairingTexts.RunStopped);
        }

        AdmitDocumentResult admitted = await host.AdmitDocumentAsync(new(plan.Index, step.Id, folder, step.Name,
            details?.Title, details?.Description, Convert.ToBase64String(bytes)), cancellationToken);

        return admitted.Created ? step : step.AlreadyThere();
    }

    private TransferStep Changed(TransferStep step)
    {
        _run.Stop(new IndexRuleException(PairingTexts.ChangedSinceComparison, PairingRefusals.Plan));
        return _run.FallShort(step, PairingTexts.ChangedSinceComparison, comparisonPassed: true);
    }

    private async Task<TransferStep> SendDossierAsync(TransferStep step, PairedThing? thing)
    {
        DossierDraft draft;
        try
        {
            draft = await local.EditDossierAsync(Workspace, Key, Guid.Parse(step.Id), cancellationToken);
        }
        catch (IndexNotFoundException)
        {
            return Changed(step);
        }

        if (thing?.DossierDigest is not { } approved || PublishPlanner.ForHost(thing, draft) is not { } sent
            || sent.RevisionId != step.Revision || sent.ExpectedRevisionId != step.PreviousRevision
            || !string.Equals(approved, IndexRequestFingerprint.OutgoingDraft(sent), StringComparison.Ordinal))
        {
            return Changed(step);
        }

        if (_run.LeftAmong(draft.SourceIds) is { Count: > 0 } left)
        {
            return step.Left(PairingTexts.NamesLeftSources(left));
        }

        if (!_run.MayWriteToHost(beforeHostWrite))
        {
            return step.Left(PairingTexts.RunStopped);
        }

        await host.SaveDossierAsync(Workspace, Key, sent, cancellationToken);
        if (sent.RevisionId != draft.RevisionId)
        {
            await KeepMineAsync(sent with { ExpectedRevisionId = draft.RevisionId });
        }

        return step;
    }

    // The person published the local version of a dossier that changed in both places. The host has it as a new
    // revision after its own, and the same revision is saved here after the newest local one, so that both places end
    // on one revision. Should this PC not take it, the step stays sent, because the host has it, and the run stops
    // with what refused. The next comparison finds the host ahead, and a fetch brings the revision here.
    private async Task KeepMineAsync(DossierDraft mine)
    {
        try
        {
            await local.SaveDossierAsync(Workspace, Key, mine, cancellationToken);
        }
        catch (Exception failure) when (TransferRun.IsRefusalOfOneStep(failure) || TransferRun.IsFailureOfTheStorage(failure))
        {
            _run.Stop(failure);
        }
    }
}
