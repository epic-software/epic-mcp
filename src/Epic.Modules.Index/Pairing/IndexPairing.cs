using Epic.Index;
using Epic.Index.Domain;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Compares, fetches and publishes over the two places of one installation.
/// </summary>
/// <remarks>
/// <para>
/// It reads both places for every call. The comparison is computed by <see cref="IndexComparer"/> and the plan by
/// <see cref="PublishPlanner"/>, each from what it is given, and the two runs are <see cref="IndexFetch"/> and
/// <see cref="IndexPublish"/>.
/// </para>
/// <para>
/// The source digests belong to one comparison. A restored store can hold different bytes under an old document ID,
/// so a later comparison reads its own evidence.
/// </para>
/// <para>
/// Every operation asks for the host first, so an installation that is not connected refuses each of them before
/// anything is read.
/// </para>
/// </remarks>
/// <param name="thisPc">This PC.</param>
/// <param name="connected">The host, or <see langword="null"/> when the installation is not connected to one.</param>
/// <param name="hostAddress">The address of the host, or <see langword="null"/> when the composition names none.</param>
/// <param name="signedInAs">Names the sign-in that the call in progress reached the host as. Without it, no plan names one.</param>
internal sealed class IndexPairing(IPairedPlace thisPc, IPairedPlace? connected, string? hostAddress = null, Func<string?>? signedInAs = null)
    : IIndexPairing
{
    /// <summary>
    /// Creates the pairing over the storages of an installation. This is the one place that turns the operations of a
    /// storage into what the pairing may use of it.
    /// </summary>
    /// <param name="storages">The storages of the installation: the database on this PC and, when connected, the host.</param>
    internal IndexPairing(IndexStorages storages)
        : this(new StoragePlace(storages.Local),
            storages.Connected ? new StoragePlace(storages.For(IndexStorage.Connected)) : null,
            storages.HostAddress, storages.SignedInAs)
    {
    }

    /// <inheritdoc/>
    public async Task<IndexComparison> CompareAsync(IndexDestination index, Guid? dossierId, CancellationToken cancellationToken) =>
        (await ReadAsync(Host(), index, dossierId, cancellationToken)).Comparison;

    /// <inheritdoc/>
    public async Task<ComparedPlan> CompareWithPlanAsync(IndexDestination index, Guid? dossierId, bool publishMine,
        CancellationToken cancellationToken)
    {
        IPairedPlace host = Host();
        RequireADossierFor(publishMine, dossierId);
        PairedListings places = await ReadAsync(host, index, dossierId, cancellationToken);
        if (WhyNothingToPublish(places, dossierId) is not null)
        {
            return new(places.Comparison, null);
        }

        PublishPlan plan = await PlanFromAsync(host, places, publishMine, cancellationToken);
        try
        {
            await NeededOperations.RequireAsync(host, NeededOperations.OfPublish(plan.WouldSend), cancellationToken);
            return new(plan.Comparison, plan);
        }
        catch (IndexRuleException refusal) when (refusal.Member == IIndexOffer.RefusedMember)
        {
            // The comparison holds, and so does a fetch. Only the way to this host is closed, and each thing says why.
            return new(plan.Comparison, PublishPlanner.LeaveAll(plan, refusal.Message));
        }
    }

    /// <inheritdoc/>
    public async Task<IndexTransfer> FetchAsync(IndexDestination index, Guid? dossierId, bool takeHost, CancellationToken cancellationToken)
    {
        IPairedPlace host = Host();
        if (takeHost && dossierId is null)
        {
            throw new IndexRuleException(PairingTexts.TakeHostNeedsADossier, nameof(takeHost));
        }

        PairedListings places = await ReadAsync(host, index, dossierId, cancellationToken);
        if (!places.Comparison.OnTheHost)
        {
            throw new IndexNotFoundException(PairingTexts.NoIndexOnTheHost);
        }

        if (dossierId is { } dossier && !places.Host.Holds(dossier))
        {
            throw new IndexNotFoundException(PairingTexts.NoDossierOnTheHost);
        }

        // A local copy lives in a workspace with the ID it has on the host, and a fetch does not make workspaces.
        if (!places.Comparison.WorkspaceOnThisPc)
        {
            throw new IndexRuleException(PairingTexts.JoinTheWorkspaceFirst(index.WorkspaceId));
        }

        return await new IndexFetch(thisPc, host, places.Comparison, takeHost, cancellationToken).RunAsync();
    }

    /// <inheritdoc/>
    public async Task<PublishPlan> PlanAsync(IndexDestination index, Guid? dossierId, bool publishMine, CancellationToken cancellationToken)
    {
        IPairedPlace host = Host();
        RequireADossierFor(publishMine, dossierId);
        PairedListings places = await ReadAsync(host, index, dossierId, cancellationToken);
        if (WhyNothingToPublish(places, dossierId) is { } missing)
        {
            throw new IndexNotFoundException(missing);
        }

        PublishPlan plan = await PlanFromAsync(host, places, publishMine, cancellationToken);
        await NeededOperations.RequireAsync(host, NeededOperations.OfPublish(plan.WouldSend), cancellationToken);
        return plan;
    }

    /// <inheritdoc/>
    public async Task<IndexTransfer> PublishAsync(PublishPlan plan, Action beforeHostWrite, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(beforeHostWrite);
        IPairedPlace host = Host();
        return await new IndexPublish(thisPc, host, plan, beforeHostWrite, cancellationToken).RunAsync();
    }

    private static void RequireADossierFor(bool publishMine, Guid? dossierId)
    {
        if (publishMine && dossierId is null)
        {
            throw new IndexRuleException(PairingTexts.PublishMineNeedsADossier, nameof(publishMine));
        }
    }

    // What this PC does not hold of what was asked, or null when it holds it.
    private static string? WhyNothingToPublish(PairedListings places, Guid? dossierId) => !places.Comparison.OnThisPc
        ? PairingTexts.NoIndexOnThisPc
        : dossierId is { } dossier && !places.Local.Holds(dossier) ? PairingTexts.NoDossierOnThisPc : null;

    // A dossier that names a document that is left is left too, so the plan needs the sources of what it would send.
    private async Task<PublishPlan> PlanFromAsync(IPlaceReads host, PairedListings places, bool publishMine, CancellationToken cancellationToken)
    {
        IndexComparison comparison = await WithDocumentContentAsync(host, places, cancellationToken);
        var here = new PlaceReader(thisPc);
        Dictionary<Guid, IReadOnlyList<string>> sources = [];
        foreach (Guid candidate in PublishPlanner.DossiersToCheck(comparison, publishMine))
        {
            sources[candidate] = await here.SourceIdsOfAsync(comparison.Index, places.Local.Dossier(candidate), cancellationToken);
        }

        return PublishPlanner.Plan(comparison, publishMine, sources);
    }

    // Read the originals a publish could send before it asks the person. A restored store can reuse an ID and its metadata,
    // so the approved plan must name the bytes as well. A host without the workspace gets nothing.
    private async Task<IndexComparison> WithDocumentContentAsync(IPlaceReads host, PairedListings places, CancellationToken cancellationToken)
    {
        IndexComparison comparison = places.Comparison;
        if (!comparison.WorkspaceOnTheHost)
        {
            return comparison;
        }

        var here = new PlaceReader(thisPc);
        List<PairedThing> things = [];
        foreach (PairedThing thing in comparison.Things)
        {
            if (thing is not { Kind: PairedKind.Document, State: PairedState.OnlyLocal, Details: { Size: { } size } details })
            {
                things.Add(thing);
                continue;
            }

            var document = new AdmitDocumentCommand(comparison.Index, thing.Id, thing.Folder ?? "", thing.Name, details.Title, details.Description, "");
            if (!await host.HasRoomForAsync(document, size, cancellationToken))
            {
                things.Add(thing with { IsTooLargeForTheHost = true });
                continue;
            }

            string? digest = await here.DigestOfAsync(comparison.Index, places.Local.Lookup.ById[thing.Id], cancellationToken);
            things.Add(digest is null
                ? thing with { State = PairedState.Clash, HeldOnly = PairedState.OnlyLocal, Note = PairingTexts.ChangedSinceComparison }
                : thing with { DocumentDigest = digest });
        }

        return comparison with { Things = things };
    }

    // These operations take no storage, so the refusal of a storage argument would name something the caller did not pass.
    private IPairedPlace Host() => connected ?? throw new IndexRuleException(PairingTexts.NotConnected, PairingRefusals.Connection);

    // Reads both places and compares them. Nothing here writes.
    private async Task<PairedListings> ReadAsync(IPlaceReads host, IndexDestination index, Guid? dossierId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(index);
        var here = new PlaceReader(thisPc);
        var there = new PlaceReader(host);
        PlaceListing local = await here.ListAsync(index, cancellationToken);
        PlaceListing onHost = await there.ListAsync(index, cancellationToken);
        if (local.Index is null && onHost.Index is null)
        {
            throw new IndexNotFoundException(PairingTexts.NoIndexAnywhere);
        }

        HashSet<string>? sources = null;
        if (dossierId is { } dossier)
        {
            DossierEntry? mine = local.Dossier(dossier);
            DossierEntry? theirs = onHost.Dossier(dossier);
            if (mine is null && theirs is null)
            {
                throw new IndexNotFoundException(PairingTexts.NoDossierAnywhere);
            }

            // One dossier is compared with the documents that its newest revision names in either place.
            sources = new(StringComparer.Ordinal);
            sources.UnionWith(await here.SourceIdsOfAsync(index, mine, cancellationToken));
            sources.UnionWith(await there.SourceIdsOfAsync(index, theirs, cancellationToken));
        }

        Dictionary<Guid, HeldRevisions> held = [];
        foreach (DifferingDossier differing in IndexComparer.DifferingDossiers(local, onHost, dossierId))
        {
            held[differing.DossierId] = await HeldAsync(here, there, index, differing, cancellationToken);
        }

        IReadOnlyDictionary<string, string> clashes =
            await new SourceContents(here, there, local, onHost).ClashesAsync(index, dossierId, cancellationToken);
        IndexComparison comparison = IndexComparer.Compare(index, dossierId, local, onHost, held, sources, clashes);
        // The name is asked for now: the host was read, so the call has a sign-in.
        return new(comparison with { HostAddress = hostAddress, SignIn = signedInAs?.Invoke() }, local, onHost);
    }

    // Asks each place for the newest revision of the other. When neither holds it, the host is also asked for the
    // revision that a publish of the local version stores: that publish may have stopped before this PC saved it.
    private static async Task<HeldRevisions> HeldAsync(PlaceReader here, PlaceReader there, IndexDestination index, DifferingDossier differing,
        CancellationToken cancellationToken)
    {
        bool onThisPc = await here.HoldsAsync(index, differing.DossierId, differing.HostRevision, cancellationToken);
        bool onTheHost = await there.HoldsAsync(index, differing.DossierId, differing.LocalRevision, cancellationToken);
        if (!onThisPc && !onTheHost)
        {
            Guid mine = PublishPlanner.RevisionOfMine(differing.DossierId, differing.LocalRevision);
            onTheHost = await there.HoldsAsync(index, differing.DossierId, mine, cancellationToken);
        }

        return new(onThisPc, onTheHost);
    }
}
