using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Holds the rules of a dossier save that depend on what a storage retains.
/// </summary>
/// <remarks>
/// A rule reads no storage: the use case gathers the facts in a unit of work and hands them over. Every storage
/// therefore decides a save alike.
/// </remarks>
public static class DossierSaveRules
{
    /// <summary>
    /// What a caller is told when an index holds no such dossier revision.
    /// </summary>
    public const string UnavailableRevision = "This dossier revision is unavailable in the selected index.";

    /// <summary>
    /// The most documents that one refusal names. Enough to correct a draft by, and no list as long as the draft makes it.
    /// </summary>
    public const int MaximumNamed = 8;

    /// <summary>
    /// Tells a repeat of a saved request from a new request and from another request that reuses its revision identity.
    /// </summary>
    /// <param name="retainedHash">
    /// The hash of the request that saved the revision which the dossier holds, in the selected index, under the
    /// identity of the request; null when it holds none.
    /// </param>
    /// <param name="identityUsed">Whether any dossier of the workspace holds a revision under the identity.</param>
    /// <param name="requestHash">The hash of the request.</param>
    /// <param name="matchesLegacy">Recognizes the same request under a hash of an older layout, or null when there is none.</param>
    /// <returns>What the identity means for the request.</returns>
    /// <remarks>Replay and reuse are judged over the whole workspace, before any rule that depends on changing state.</remarks>
    public static DossierReplay Replay(string? retainedHash, bool identityUsed, string requestHash, Func<string, bool>? matchesLegacy = null)
    {
        if (retainedHash is null)
        {
            return identityUsed ? DossierReplay.Conflict : DossierReplay.New;
        }

        return string.Equals(retainedHash, requestHash, StringComparison.Ordinal) || matchesLegacy?.Invoke(retainedHash) == true
            ? DossierReplay.Repeat
            : DossierReplay.Conflict;
    }

    /// <summary>
    /// Requires that a draft was made from the current revision of its dossier, or makes a dossier that is new.
    /// </summary>
    /// <param name="dossierId">The dossier of the draft.</param>
    /// <param name="expectedRevisionId">The revision the draft was read from, or null for a new dossier.</param>
    /// <param name="headRevisionId">The current revision of the dossier in the selected index, or null when it holds no such dossier.</param>
    /// <param name="usedElsewhere">Whether another index of the workspace holds a dossier under the identity.</param>
    /// <exception cref="IndexNotFoundException">The draft expects a revision of a dossier that the index does not hold.</exception>
    /// <exception cref="IndexRuleException">A new dossier takes the identity of a dossier in another index of the workspace.</exception>
    /// <exception cref="IndexConflictException">The dossier changed after the draft was read.</exception>
    /// <remarks>
    /// A dossier that is not in the index did not change, so a draft that expects one of its revisions is not found
    /// and no conflict: it was read somewhere else.
    /// </remarks>
    public static void RequireHead(Guid dossierId, Guid? expectedRevisionId, Guid? headRevisionId, bool usedElsewhere)
    {
        if (headRevisionId is null)
        {
            if (expectedRevisionId is not null)
            {
                throw new IndexNotFoundException(usedElsewhere ? InAnotherIndex(dossierId) : NotInThisStorage(dossierId));
            }

            if (usedElsewhere)
            {
                throw new IndexRuleException(InAnotherIndex(dossierId));
            }
        }
        else if (headRevisionId != expectedRevisionId)
        {
            throw new IndexConflictException("The dossier changed. Reload its current revision before saving.");
        }
    }

    /// <summary>
    /// Requires that a composition stays within what one save may hold, before any document is read for it.
    /// </summary>
    /// <param name="revision">The admitted composition of a new request. A repeat is answered without this rule.</param>
    /// <exception cref="IndexRuleException">The composition has too many subpages or too many citations.</exception>
    public static void RequireBounds(DossierRevision revision)
    {
        ArgumentNullException.ThrowIfNull(revision);
        if (revision.Subpages.Length > DossierRevision.MaximumSubpages)
        {
            throw new IndexRuleException($"A dossier may have at most {DossierRevision.MaximumSubpages} subpages, and this draft has " +
                $"{revision.Subpages.Length}. Split it into smaller dossiers.", nameof(DossierDraft.Subpages));
        }

        long citations = revision.Statements.Sum(static statement => (long)statement.SourceReferences.Length);
        if (citations > DossierRevision.MaximumCitations)
        {
            throw new IndexRuleException($"The statements of a dossier may list at most {DossierRevision.MaximumCitations} sources together, and this " +
                $"draft lists {citations}. Split it into smaller dossiers.", nameof(DossierDraft.Statements));
        }
    }

    /// <summary>
    /// Requires that the index of a dossier holds every document the dossier attaches.
    /// </summary>
    /// <param name="sourceIds">The documents the composition attaches.</param>
    /// <param name="retained">The documents among them that the index holds.</param>
    /// <exception cref="IndexRuleException">The index does not hold one of the documents.</exception>
    public static void RequireSources(IReadOnlyCollection<string> sourceIds, IEnumerable<DossierSource> retained)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        ArgumentNullException.ThrowIfNull(retained);
        string[] missing = [.. sourceIds.Except(retained.Select(static source => source.Id), StringComparer.Ordinal)];
        if (missing.Length > 0)
        {
            throw new IndexRuleException(
                $"This index has no document {string.Join(", ", missing.Take(MaximumNamed))}. The sourceIds of a dossier name documents of its own index.");
        }
    }

    /// <summary>
    /// Tells the statement revisions a dossier does not retain yet from the ones it does, which may not change.
    /// </summary>
    /// <param name="statements">The distinct statement revisions of the composition.</param>
    /// <param name="retained">The revisions among them that the dossier retains, by revision identity.</param>
    /// <returns>The revisions that the save keeps, in the order of the composition.</returns>
    /// <exception cref="IndexConflictException">A retained statement revision is supplied with other content.</exception>
    /// <remarks>Sources are compared by value, so the text a retained revision was stored as does not matter.</remarks>
    public static IReadOnlyList<StatementRevision> NewStatements(IEnumerable<StatementRevision> statements,
        IReadOnlyDictionary<Guid, RetainedStatement> retained)
    {
        ArgumentNullException.ThrowIfNull(statements);
        ArgumentNullException.ThrowIfNull(retained);
        var added = new List<StatementRevision>();
        foreach (StatementRevision statement in statements)
        {
            if (!retained.TryGetValue(statement.RevisionId, out RetainedStatement? original))
            {
                added.Add(statement);
            }
            else if (original.StatementId != statement.StatementId || original.Markdown != statement.Content
                || !original.ReadSources().SequenceEqual(statement.SourceReferences.Select(SourceReferenceDraft.FromDomain)))
            {
                throw new IndexConflictException("A pinned statement revision cannot be changed. Supply a new revision ID.");
            }
        }

        return added;
    }

    /// <summary>
    /// Decides how a page of a composition is pinned.
    /// </summary>
    /// <param name="page">The admitted page.</param>
    /// <param name="dossierId">The dossier of the composition.</param>
    /// <param name="ownerDossierId">The dossier of the workspace that has the page, or null when none has.</param>
    /// <param name="unchangedRevisionId">
    /// The retained revision of the page that holds exactly its content, or null when the dossier retains none.
    /// </param>
    /// <returns>That the page is new, that a retained revision is pinned again, or that a new revision is kept.</returns>
    /// <exception cref="IndexRuleException">The page belongs to another dossier of the workspace.</exception>
    public static DossierPagePin Pin(DossierPage page, Guid dossierId, Guid? ownerDossierId, Guid? unchangedRevisionId)
    {
        if (ownerDossierId is null)
        {
            return new(page, IsNewPage: true, RetainedRevisionId: null);
        }

        return ownerDossierId == dossierId
            ? new(page, IsNewPage: false, unchangedRevisionId)
            : throw PageOfAnotherDossier();
    }

    /// <summary>
    /// States the rule that a page belongs to one dossier of a workspace, as a caller is told it.
    /// </summary>
    /// <param name="innerException">
    /// The rejection by a storage that restates the rule, or null when <see cref="Pin"/> decides it.
    /// </param>
    /// <returns>The refusal, the same from this rule and from every storage that guards it.</returns>
    public static IndexRuleException PageOfAnotherDossier(Exception? innerException = null) =>
        new("Choose pages in this dossier.", innerException: innerException);

    private static string NotInThisStorage(Guid dossierId) =>
        $"This storage has no dossier with the ID {dossierId} in this workspace. Save the draft to the storage it was read from, or leave out " +
        "expectedRevisionId to make the dossier here.";

    private static string InAnotherIndex(Guid dossierId) =>
        $"The dossier {dossierId} is in another index of this workspace. Save the draft to that index, or give it a new dossierId " +
        "and leave out expectedRevisionId to make a dossier here.";
}
