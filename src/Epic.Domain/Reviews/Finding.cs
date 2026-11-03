using Epic.Domain.Reviews.Flag;

namespace Epic.Domain.Reviews;

/// <summary>
/// Keeps concern identity stable while current content advances independently of its initial evidence.
/// </summary>
/// <remarks>
/// Immutable and safe for concurrent reads. Methods return replacement state and never persist or publish.
/// Applications must enforce optimistic concurrency and immutable revision identity on save. Resolution policy remains unspecified.
/// </remarks>
public sealed class Finding
{
    /// <summary>
    /// Preserves concern identity independently of any Flag.
    /// </summary>
    public FindingId Id { get; }

    /// <summary>
    /// Retains an opaque owner without inventing its business schema.
    /// </summary>
    public OwnerReference Owner { get; }

    /// <summary>
    /// Preserves the actual creation basis.
    /// </summary>
    public FindingOrigin Origin { get; }

    /// <summary>
    /// References the exact initial evidence; revisions never overwrite it.
    /// </summary>
    public ConcernContentRevision InitialContentRevision { get; }

    /// <summary>
    /// References current evidence independently of the initial basis.
    /// </summary>
    public ConcernContentRevision CurrentContentRevision { get; }

    /// <summary>
    /// Provides repository-qualified initial identity without using a digest as a key.
    /// </summary>
    public RevisionReference InitialContentRevisionId => InitialContentRevision.Reference;

    /// <summary>
    /// Provides repository-qualified current identity.
    /// </summary>
    public RevisionReference CurrentContentRevisionId => CurrentContentRevision.Reference;

    /// <summary>
    /// Preserves original creation time and offset.
    /// </summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>
    /// Preserves the last local transition time and offset.
    /// </summary>
    public DateTimeOffset UpdatedAt { get; }

    /// <summary>
    /// References independent communication roots without owning their editing lifecycle.
    /// </summary>
    public EvidenceList<RemarkId> RemarkIds { get; }

    private Finding(FindingId id, OwnerReference owner, FindingOrigin origin, ConcernContentRevision initial,
        ConcernContentRevision current, DateTimeOffset createdAt, DateTimeOffset updatedAt, EvidenceList<RemarkId> remarkIds)
    {
        Id = id; Owner = owner; Origin = origin; InitialContentRevision = initial; CurrentContentRevision = current;
        CreatedAt = createdAt; UpdatedAt = updatedAt; RemarkIds = remarkIds;
    }

    /// <summary>
    /// Establishes a concern without inventing raising or accepting actors.
    /// </summary>
    /// <param name="id">Caller-assigned stable identity.</param>
    /// <param name="owner">Opaque owner key.</param>
    /// <param name="content">Already admitted immutable content.</param>
    /// <param name="createdAt">Original creation time and offset.</param>
    /// <returns>A concern whose initial and current pointers share the supplied revision.</returns>
    /// <exception cref="ArgumentNullException">A required reference is null.</exception>
    public static Finding CreateDirect(FindingId id, OwnerReference owner, ConcernContentRevision content, DateTimeOffset createdAt) =>
        Create(id, owner, FindingOrigin.Direct, content, createdAt);

    /// <summary>
    /// Creates acceptance output only through the Flag transition.
    /// </summary>
    /// <param name="id">Non-null newly established concern identity.</param>
    /// <param name="owner">Non-null owner retained from the Flag.</param>
    /// <param name="flagId">Non-null actual originating Flag.</param>
    /// <param name="content">Exact accepted revision, already admitted by the caller.</param>
    /// <param name="createdAt">Original acceptance time and offset.</param>
    /// <returns>Initial concern state without publication or resolution policy.</returns>
    /// <exception cref="ArgumentNullException">A required value is absent.</exception>
    internal static Finding FromAcceptedFlag(FindingId id, OwnerReference owner, FlagId flagId,
        ConcernContentRevision content, DateTimeOffset createdAt) => Create(id, owner, FindingOrigin.FromAcceptedFlag(flagId), content, createdAt);

    /// <summary>
    /// Validates retained state without replaying historical transitions.
    /// </summary>
    public static Finding Rehydrate(FindingId id, OwnerReference owner, FlagId? sourceFlagId,
        ConcernContentRevision initial, ConcernContentRevision current, DateTimeOffset createdAt,
        DateTimeOffset updatedAt, IReadOnlyList<RemarkId> remarkIds)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(remarkIds);
        DomainGuard.SameRepository(initial.Reference.Scope, current.Reference.Scope);
        DomainGuard.Chronology(updatedAt, createdAt, nameof(updatedAt));
        if (initial.Reference == current.Reference && !initial.HasSameContent(current))
            throw new ArgumentException("A revision identity cannot refer to different evidence.", nameof(current));
        var links = new EvidenceList<RemarkId>(remarkIds);
        if (links.Distinct().Count() != links.Count)
            throw new ArgumentException("A Finding cannot link the same Remark twice.", nameof(remarkIds));
        var origin = sourceFlagId is null ? FindingOrigin.Direct : FindingOrigin.FromAcceptedFlag(sourceFlagId);
        return new(id, owner, origin, initial, current, createdAt, updatedAt, links);
    }

    private static Finding Create(FindingId id, OwnerReference owner, FindingOrigin origin, ConcernContentRevision content, DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(content);
        return new(id, owner, origin, content, content, createdAt, createdAt, new([]));
    }

    /// <summary>
    /// Advances current evidence without rewriting the initial revision.
    /// </summary>
    /// <param name="content">New immutable artifact in the same repository with a previously unused identity.</param>
    /// <param name="updatedAt">Transition time, no earlier than UpdatedAt; its offset is retained.</param>
    /// <returns>Replacement state, or this instance for identical current content and identity.</returns>
    /// <exception cref="ArgumentException">Content is null, crosses repository scope, or reuses a pinned identity for different content.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Time precedes the previous transition.</exception>
    /// <remarks>Previously used revision identities beyond the two retained pointers must be protected by the revision store.</remarks>
    public Finding Revise(ConcernContentRevision content, DateTimeOffset updatedAt)
    {
        ArgumentNullException.ThrowIfNull(content);
        DomainGuard.Chronology(updatedAt, UpdatedAt, nameof(updatedAt));
        DomainGuard.SameRepository(CurrentContentRevision.Reference.Scope, content.Reference.Scope);
        if (content.Reference == CurrentContentRevision.Reference)
        {
            if (!content.HasSameContent(CurrentContentRevision)) throw new ArgumentException("A revision identity cannot be rewritten.", nameof(content));
            return this;
        }
        if (content.Reference == InitialContentRevision.Reference)
            throw new ArgumentException("A later edit requires a new revision identity.", nameof(content));
        return new(Id, Owner, Origin, InitialContentRevision, content, CreatedAt, updatedAt, RemarkIds);
    }

    /// <summary>
    /// Links independent communication without incorporating its private state.
    /// </summary>
    /// <param name="remark">Communication that names this Finding.</param>
    /// <param name="updatedAt">Transition time, no earlier than UpdatedAt.</param>
    /// <returns>Replacement state, or this instance when already linked.</returns>
    /// <exception cref="ArgumentException">The Remark is null or belongs to another Finding.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Time precedes the previous transition.</exception>
    public Finding LinkRemark(Remark remark, DateTimeOffset updatedAt)
    {
        ArgumentNullException.ThrowIfNull(remark);
        DomainGuard.Chronology(updatedAt, UpdatedAt, nameof(updatedAt));
        if (remark.FindingId != Id) throw new ArgumentException("The Remark belongs to another Finding.", nameof(remark));
        if (RemarkIds.Contains(remark.Id)) return this;
        return new(Id, Owner, Origin, InitialContentRevision, CurrentContentRevision, CreatedAt, updatedAt, new(RemarkIds.Append(remark.Id)));
    }
}
