using Epic.Index;
using Epic.Index.Domain;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Compares, fetches and publishes over the two storages of one installation.
/// </summary>
/// <remarks>
/// <para>
/// It reads both places for every call. The comparison is computed by <see cref="IndexComparer"/> and the plan by
/// <see cref="PublishPlanner"/>, each from what it is given, and the two runs are <see cref="IndexFetch"/> and
/// <see cref="IndexPublish"/>.
/// </para>
/// <para>
/// Between two calls it keeps one thing: the digests of documents that were found, for each place
/// (<see cref="DocumentDigests"/>). A document does not change after its upload, so they save reads and decide nothing
/// that a read would decide otherwise.
/// </para>
/// <para>
/// Every operation asks for the storage of the host first, so an installation that is not connected refuses each of
/// them before anything is read.
/// </para>
/// </remarks>
/// <param name="storages">The storages of the installation: the database on this PC and, when connected, the host.</param>
internal sealed class IndexPairing(IndexStorages storages) : IIndexPairing
{
    private readonly DocumentDigests _onThisPc = new();
    private readonly DocumentDigests _onTheHost = new();

    /// <inheritdoc/>
    public async Task<IndexComparison> CompareAsync(IndexDestination index, Guid? dossierId, CancellationToken cancellationToken) =>
        (await ReadAsync(Host(), index, dossierId, cancellationToken)).Comparison;

    /// <inheritdoc/>
    public async Task<ComparedPlan> CompareWithPlanAsync(IndexDestination index, Guid? dossierId, bool publishMine,
        CancellationToken cancellationToken)
    {
        try
        {
            PublishPlan plan = await PlanAsync(index, dossierId, publishMine, cancellationToken);
            return new(plan.Comparison, plan);
        }
        catch (IndexNotFoundException)
        {
            return new(await CompareAsync(index, dossierId, cancellationToken), null);
        }
    }

    public async Task<IndexTransfer> FetchAsync(IndexDestination index, Guid? dossierId, bool takeHost, CancellationToken cancellationToken)
    {
        IndexOperations host = Host();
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

        return await new IndexFetch(storages.Local, host, places.Comparison, places.Host, takeHost, cancellationToken).RunAsync();
    }

    /// <inheritdoc/>
    public async Task<PublishPlan> PlanAsync(IndexDestination index, Guid? dossierId, bool publishMine, CancellationToken cancellationToken)
    {
        IndexOperations host = Host();
        if (publishMine && dossierId is null)
        {
            throw new IndexRuleException(PairingTexts.PublishMineNeedsADossier, nameof(publishMine));
        }

        PairedListings places = await ReadAsync(host, index, dossierId, cancellationToken);
        if (!places.Comparison.OnThisPc)
        {
            throw new IndexNotFoundException(PairingTexts.NoIndexOnThisPc);
        }

        if (dossierId is { } dossier && !places.Local.Holds(dossier))
        {
            throw new IndexNotFoundException(PairingTexts.NoDossierOnThisPc);
        }

        // A dossier that names a document that is left is left too, so the plan needs the sources of what it would send.
        var local = new PlaceReader(storages.Local, _onThisPc);
        Dictionary<Guid, IReadOnlyList<string>> sources = [];
        foreach (Guid candidate in PublishPlanner.DossiersToCheck(places.Comparison, publishMine))
        {
            sources[candidate] = await local.SourceIdsOfAsync(index, places.Local.Dossier(candidate), cancellationToken);
        }

        PublishPlan plan = PublishPlanner.Plan(places.Comparison, publishMine, sources);
        await NeededOperations.RequireAsync(host, NeededOperations.OfPublish(plan.WouldSend), cancellationToken);
        return plan;
    }

    /// <inheritdoc/>
    public async Task<IndexTransfer> PublishAsync(PublishPlan plan, Action beforeHostWrite, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(beforeHostWrite);
        IndexOperations host = Host();
        return await new IndexPublish(storages.Local, host, plan, _onTheHost, beforeHostWrite, cancellationToken).RunAsync();
    }

    // These operations take no storage, so the refusal of a storage argument would name something the caller did not pass.
    private IndexOperations Host() => storages.Connected
        ? storages.For(IndexStorage.Connected)
        : throw new IndexRuleException(PairingTexts.NotConnected, PairingRefusals.Connection);

    // Reads both places and compares them. Nothing here writes.
    private async Task<PairedListings> ReadAsync(IndexOperations host, IndexDestination index, Guid? dossierId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(index);
        var here = new PlaceReader(storages.Local, _onThisPc);
        var there = new PlaceReader(host, _onTheHost);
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
        return new(comparison with { HostAddress = storages.HostAddress }, local, onHost);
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
