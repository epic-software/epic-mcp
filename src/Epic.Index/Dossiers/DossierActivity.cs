using System.Text.Json.Serialization;
using Epic.Index.Domain;
using Epic.Index.Lists;

namespace Epic.Index;

/// <summary>
/// Captures the saved metadata and pins needed to compare revisions without loading page bodies.
/// </summary>
public sealed record DossierActivitySnapshot(Guid RevisionId, int Sequence, DateTimeOffset? CreatedAtUtc, string Title,
    string Description, string ExecutiveSummary, DossierActivityPage MainPage, DossierLink[] Subpages, DossierActivitySource[] Sources);

/// <summary>
/// Pins the main page identity, revision and label without reading its body.
/// </summary>
public sealed record DossierActivityPage(Guid PageId, Guid RevisionId, string Title);

/// <summary>
/// Retains source identity and filename for attachment comparisons.
/// </summary>
public sealed record DossierActivitySource(string Id, string FileName);

/// <summary>
/// Names a derived change and, when relevant, its page title or filename.
/// </summary>
/// <param name="Kind">What changed: dossierCreated, titleUpdated, descriptionUpdated, summaryUpdated, mainPageSelected, mainPageUpdated, pageAdded, pageUpdated, guidanceUpdated, pageMoved, pageRemoved, pagesReordered, sourceAdded, sourceRemoved or revisionSaved.</param>
/// <param name="Subject">The page title or filename the change concerns; null when it concerns the dossier as a whole.</param>
public sealed record DossierActivityChange(string Kind, string? Subject = null);

/// <summary>
/// Reports changes against the preceding saved revision; a null time preserves missing historical provenance.
/// </summary>
/// <param name="RevisionId">ID of the saved revision.</param>
/// <param name="Sequence">Place of the revision in the dossier history, starting at 1.</param>
/// <param name="CreatedAtUtc">When the revision was saved; null when the time was not recorded.</param>
/// <param name="Changes">What changed compared with the revision before it.</param>
/// <param name="DetailsOmitted">Whether the change list or its labels were shortened to fit a page.</param>
public sealed record DossierActivityEntry(
    Guid RevisionId,
    int Sequence,
    DateTimeOffset? CreatedAtUtc,
    DossierActivityChange[] Changes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool DetailsOmitted = false);

/// <summary>
/// Returns recent revisions and an exclusive sequence cursor, or null when no older batch remains.
/// </summary>
/// <param name="Revisions">At most <see cref="MaximumRevisions"/> revisions, newest first.</param>
/// <param name="NextBeforeSequence">Pass as beforeSequence to read older revisions; null when no older revision remains. It is the sequence of the oldest revision of this batch.</param>
public sealed record DossierActivityResult(DossierActivityEntry[] Revisions, int? NextBeforeSequence)
{
    /// <summary>
    /// The most revisions that one batch holds.
    /// </summary>
    public const int MaximumRevisions = 25;
}

public sealed partial class IndexDossiers
{
    // Keep batches of long labels small even when their JSON encodes compactly.
    private const int MaximumActivityText = 1024 * 1024;
    private const int ChangeText = 64;

    // Leave room for the enclosing JSON and the continuation even when the first revision has many changes.
    private const int ActivityEnvelopeBytes = 256;
    private const int ActivityEntryBytes = IndexListPages.MaximumPageBytes - ActivityEnvelopeBytes;

    /// <summary>
    /// Compares each revision with its predecessor, including the predecessor beyond the visible batch.
    /// </summary>
    /// <param name="workspaceId">The owning workspace.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier whose saved history is requested.</param>
    /// <param name="beforeSequence">A positive exclusive upper bound, or null for the newest revisions.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>At most 25 revisions in descending sequence order and an optional continuation cursor.</returns>
    /// <remarks>
    /// A batch holds fewer revisions when the names of their changes are long, and always at least one while revisions
    /// remain. An oversized first revision retains its identity with shortened change details. The cursor continues behind the last revision in the batch.
    /// </remarks>
    /// <exception cref="IndexRuleException">The cursor is zero or negative.</exception>
    public async Task<DossierActivityResult> ReadDossierActivityAsync(Guid workspaceId, string shortKey, Guid dossierId, int? beforeSequence,
        CancellationToken cancellationToken)
    {
        if (beforeSequence is <= 0)
        {
            throw new IndexRuleException("Choose a positive revision number.", nameof(beforeSequence));
        }

        DossierActivitySnapshot[] snapshots = await store.ReadDossierActivityAsync(workspaceId, shortKey, dossierId, beforeSequence,
            DossierActivityResult.MaximumRevisions + 1, cancellationToken).ConfigureAwait(false);
        var revisions = new List<DossierActivityEntry>();
        long text = 0;
        long bytes = ActivityEnvelopeBytes;
        foreach ((int index, DossierActivitySnapshot current) in snapshots.Take(DossierActivityResult.MaximumRevisions).Index())
        {
            DossierActivityChange[] changes = Changes(current, snapshots.ElementAtOrDefault(index + 1));
            text += changes.Sum(static change => ChangeText + (long)(change.Subject?.Length ?? 0));
            if (revisions.Count > 0 && text > MaximumActivityText)
            {
                break;
            }

            var entry = new DossierActivityEntry(current.RevisionId, current.Sequence, current.CreatedAtUtc, changes);
            int size = DossierAnswerBounds.Bytes(entry) + 1;
            if (size > IndexListPages.MaximumPageBytes - bytes)
            {
                if (revisions.Count == 0)
                {
                    revisions.Add(Shorten(entry));
                }

                break;
            }

            revisions.Add(entry);
            bytes += size;
        }

        return new([.. revisions], snapshots.Length > revisions.Count ? revisions[^1].Sequence : null);
    }

    private static DossierActivityEntry Shorten(DossierActivityEntry entry)
    {
        var retained = new List<DossierActivityChange>();
        int bytes = ActivityEnvelopeBytes;
        foreach (DossierActivityChange change in entry.Changes)
        {
            DossierActivityChange detail = change.Subject is { } subject
                ? change with { Subject = DossierAnswerBounds.DisplayText(subject) }
                : change;
            int size = DossierAnswerBounds.Bytes(detail) + 1;
            if (size > ActivityEntryBytes - bytes)
            {
                break;
            }

            retained.Add(detail);
            bytes += size;
        }

        return entry with { Changes = [.. retained], DetailsOmitted = true };
    }

    private static DossierActivityChange[] Changes(DossierActivitySnapshot current, DossierActivitySnapshot? previous)
    {
        if (previous is null)
        {
            return [new("dossierCreated")];
        }

        var changes = new List<DossierActivityChange>();
        if (current.Title != previous.Title)
        {
            changes.Add(new("titleUpdated", current.Title));
        }

        if (current.Description != previous.Description)
        {
            changes.Add(new("descriptionUpdated"));
        }

        if (current.ExecutiveSummary != previous.ExecutiveSummary)
        {
            changes.Add(new("summaryUpdated"));
        }

        if (current.MainPage.PageId != previous.MainPage.PageId)
        {
            changes.Add(new("mainPageSelected", current.MainPage.Title));
        }
        else if (current.MainPage.RevisionId != previous.MainPage.RevisionId)
        {
            changes.Add(new("mainPageUpdated", current.MainPage.Title));
        }

        Dictionary<Guid, DossierLink> previousPages = previous.Subpages.ToDictionary(page => page.PageId);
        Dictionary<Guid, DossierLink> currentPages = current.Subpages.ToDictionary(page => page.PageId);
        foreach (DossierLink page in current.Subpages)
        {
            if (!previousPages.TryGetValue(page.PageId, out DossierLink? older))
            {
                changes.Add(new("pageAdded", page.Title));
            }
            else
            {
                if (page.RevisionId != older.RevisionId)
                {
                    changes.Add(new("pageUpdated", page.Title));
                }

                if (page.WhenToRead != older.WhenToRead)
                {
                    changes.Add(new("guidanceUpdated", page.Title));
                }

                if (page.ParentPageId != older.ParentPageId)
                {
                    changes.Add(new("pageMoved", page.Title));
                }
            }
        }
        changes.AddRange(previous.Subpages.Where(page => !currentPages.ContainsKey(page.PageId))
            .Select(page => new DossierActivityChange("pageRemoved", page.Title)));
        ILookup<Guid?, Guid> previousOrder = SiblingOrder(previous.Subpages, currentPages);
        ILookup<Guid?, Guid> currentOrder = SiblingOrder(current.Subpages, previousPages);
        if (previousOrder.Any(siblings => !siblings.SequenceEqual(currentOrder[siblings.Key])))
        {
            changes.Add(new("pagesReordered"));
        }

        changes.AddRange(current.Sources.ExceptBy(previous.Sources.Select(source => source.Id), source => source.Id)
            .Select(source => new DossierActivityChange("sourceAdded", source.FileName)));
        changes.AddRange(previous.Sources.ExceptBy(current.Sources.Select(source => source.Id), source => source.Id)
            .Select(source => new DossierActivityChange("sourceRemoved", source.FileName)));
        return changes.Count == 0 ? [new("revisionSaved")] : changes.ToArray();
    }

    private static ILookup<Guid?, Guid> SiblingOrder(DossierLink[] pages, Dictionary<Guid, DossierLink> otherRevision) =>
        pages.Where(page => otherRevision.TryGetValue(page.PageId, out DossierLink? other) && page.ParentPageId == other.ParentPageId)
            .ToLookup(page => page.ParentPageId, page => page.PageId);
}
