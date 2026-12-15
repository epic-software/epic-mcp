using Epic.Index.Domain;

namespace Epic.Index.Pairing;

/// <summary>
/// Runs one fetch: brings into the local storage what a comparison found only on the host, and the newest revision of
/// a dossier where the host is ahead.
/// </summary>
/// <remarks>
/// <para>
/// The order is the index, the folders, the documents and the dossiers, because the local storage checks a dossier
/// revision against its sources. A document keeps the ID and the bytes it has on the host, and a dossier revision
/// keeps its ID.
/// </para>
/// <para>
/// Every write goes to the local storage. The host is only read, and what a fetch gets of it has no write. One instance
/// serves one run.
/// </para>
/// </remarks>
/// <param name="local">This PC, where a fetch writes.</param>
/// <param name="host">The host, which a fetch reads.</param>
/// <param name="places">The comparison and its pinned source evidence.</param>
/// <param name="takeHost">
/// For the one dossier of the comparison, when it changed in both places: whether the version of the host is saved as
/// the next local revision.
/// </param>
/// <param name="cancellationToken">Cancels the run. What it stored before stays.</param>
internal sealed class IndexFetch(IPairedPlace local, IPlaceReads host, PairedListings places, bool takeHost,
    CancellationToken cancellationToken)
{
    private readonly TransferRun _run = new(PairingTexts.IndexNotMadeOnThisPc, cancellationToken);

    private Guid Workspace => places.Comparison.Index.WorkspaceId;

    private string Key => places.Comparison.Index.ShortKey;

    /// <summary>
    /// Carries out the fetch.
    /// </summary>
    /// <returns>
    /// What was brought and what was already there, in the order of the run, and then what the comparison left: a
    /// clash, and a dossier that changed in both places without the choice of the person.
    /// </returns>
    /// <exception cref="IndexRuleException">The host does not offer an operation that the fetch needs. Nothing was stored.</exception>
    /// <exception cref="IndexStorageException">The host could not be asked what it offers. Nothing was stored.</exception>
    /// <exception cref="OperationCanceledException">The run was cancelled.</exception>
    internal async Task<IndexTransfer> RunAsync()
    {
        IndexComparison comparison = places.Comparison;
        bool documents = comparison.Things.Any(thing => thing is { Kind: PairedKind.Document, State: PairedState.OnlyOnHost });
        // A dossier can pin a document we are bringing even when its own conflict stays unresolved.
        PairedThing[] evidence = documents
            ? [.. comparison.Things.Where(thing => thing is { Kind: PairedKind.Dossier, HostRevision: not null })]
            : [];
        await NeededOperations.RequireAsync(host, NeededOperations.OfFetch(documents, comparison.Things.Any(ShouldFetchDossier),
            evidence.Length > 0), cancellationToken);
        foreach (PairedThing dossier in evidence)
        {
            await places.HostReader.SourceIdsOfAsync(comparison.Index, places.Host.Dossier(Guid.Parse(dossier.Id)), cancellationToken);
        }

        List<TransferStep> left = [];
        foreach (PairedThing thing in comparison.Things)
        {
            switch (thing)
            {
                case { HeldOnly: PairedState.OnlyLocal }:
                    // A document of this PC alone. That it clashes with one of the host is said with the one of the host.
                    break;
                case { State: PairedState.Clash }:
                    left.Add(thing.ToStep().Left(thing.Note ?? PairingTexts.Clashes));
                    if (thing.Kind == PairedKind.Document)
                    {
                        _run.LeaveDocument(thing.Id, thing.Name);
                    }

                    break;
                case { Kind: PairedKind.Dossier, State: PairedState.ChangedInBoth } when !takeHost:
                    left.Add(thing.ToStep(thing.LocalRevision).Left(PairingTexts.ChangedInBoth));
                    break;
                case { Kind: PairedKind.Dossier } when ShouldFetchDossier(thing):
                    await _run.StepAsync(thing.ToStep(thing.LocalRevision, thing.HostRevision), null, () => BringDossierAsync(thing));
                    break;
                case { Kind: PairedKind.Index, State: PairedState.OnlyOnHost }:
                    await _run.StepAsync(thing.ToStep(), null, () => MakeIndexAsync(thing));
                    break;
                case { Kind: PairedKind.Folder, State: PairedState.OnlyOnHost }:
                    await _run.StepAsync(thing.ToStep(), null, () => MakeFolderAsync(thing));
                    break;
                case { Kind: PairedKind.Document, State: PairedState.OnlyOnHost }:
                    await _run.StepAsync(thing.ToStep(), thing.Folder ?? "", () => BringDocumentAsync(thing));
                    break;
                default:
                    // The same in both places, only on this PC, or newer on this PC: a fetch has nothing to bring.
                    break;
            }
        }

        return new(comparison.Index, comparison.DossierId, [.. _run.Steps, .. left], _run.Stopped)
        {
            FellShort = _run.FellShort,
            ComparisonPassed = _run.ComparisonPassed
        };
    }

    private bool ShouldFetchDossier(PairedThing thing) => thing.Kind == PairedKind.Dossier
        && (thing.State is PairedState.OnlyOnHost or PairedState.HostAhead || (takeHost && thing.State == PairedState.ChangedInBoth));

    private async Task<TransferStep> MakeIndexAsync(PairedThing thing)
    {
        try
        {
            await local.CreateIndexAsync(Workspace, Key, thing.Details?.Title ?? thing.Name, thing.Details?.Description ?? "",
                cancellationToken);
            return thing.ToStep();
        }
        catch (IndexConflictException)
        {
            // The key is in use: the index was made here since the comparison.
            return thing.ToStep().AlreadyThere();
        }
    }

    private async Task<TransferStep> MakeFolderAsync(PairedThing thing)
    {
        try
        {
            await local.CreateFolderAsync(Workspace, Key, thing.Name, cancellationToken);
            return thing.ToStep();
        }
        catch (IndexConflictException)
        {
            // The name is in use: the folder is there.
            return thing.ToStep().AlreadyThere();
        }
    }

    // The bytes as they were uploaded, so that the copy has the size of the original and compares as the same. A document
    // does not change after it is stored, so bytes that are not the whole original must not become the copy: the next
    // comparison would find two documents under one ID.
    private async Task<TransferStep> BringDocumentAsync(PairedThing thing)
    {
        byte[] bytes = await host.ReadOriginalAsync(Workspace, Key, thing.Id, cancellationToken);
        if (thing.Details?.Size is { } listed && listed != bytes.Length)
        {
            return _run.FallShort(thing.ToStep(), PairingTexts.NotArrivedWhole(listed, bytes.Length), comparisonPassed: true);
        }

        if (!places.HostReader.MatchesSources(thing.Id, bytes))
        {
            return _run.FallShort(thing.ToStep(), PairingTexts.DifferentSource, comparisonPassed: true);
        }

        AdmitDocumentResult admitted = await local.AdmitDocumentAsync(new(places.Comparison.Index, thing.Id, thing.Folder ?? "",
            thing.Name, thing.Details?.Title, thing.Details?.Description, Convert.ToBase64String(bytes)), cancellationToken);
        return admitted.Created ? thing.ToStep() : thing.ToStep().AlreadyThere();
    }

    // The newest revision of the host, saved here under the ID it has there, after the newest local revision. So the
    // local work stays readable as earlier revisions, also when the person took the version of the host.
    private async Task<TransferStep> BringDossierAsync(PairedThing thing)
    {
        TransferStep step = thing.ToStep(thing.LocalRevision, thing.HostRevision);
        var dossierId = Guid.Parse(thing.Id);
        DossierDraft draft = await host.EditDossierAsync(Workspace, Key, dossierId, cancellationToken);
        if (draft.RevisionId != thing.HostRevision)
        {
            // Its sources are not the ones that were compared, so nothing shows that this PC holds the same content.
            return _run.FallShort(step, PairingTexts.ChangedOnTheHostSinceComparison, comparisonPassed: true);
        }

        if (_run.LeftAmong(draft.SourceIds) is { Count: > 0 } left)
        {
            return step.Left(PairingTexts.NamesLeftSources(left));
        }

        await local.SaveDossierAsync(Workspace, Key, draft with { DossierId = dossierId, ExpectedRevisionId = thing.LocalRevision },
            cancellationToken);
        return step with { Revision = draft.RevisionId };
    }
}
