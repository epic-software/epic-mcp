using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Code;
using Epic.Reviews.Domain.Flag;

namespace Epic.Reviews.Domain;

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
    /// Exposes the repository that admits this Finding's evidence.
    /// </summary>
    public RepositoryKey Repository => InitialContentRevisionId.Scope.RepositoryKey;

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

#pragma warning disable IDE1006 // EF Core binds this field-only navigation by its exact name; renaming it needs a model snapshot change.
    private readonly List<Note> notes = [];
#pragma warning restore IDE1006

    /// <summary>
    /// Owns local annotations without exposing mutable membership.
    /// </summary>
    /// <remarks>Each access copies all notes into a new list. Enumeration does not expose mutable aggregate membership.</remarks>
    public EvidenceList<Note> Notes => new(notes);

    private Finding()
    {
        Id = null!; Owner = null!; Origin = null!;
        InitialContentRevision = null!; CurrentContentRevision = null!;
    }

    private Finding(FindingId id, OwnerReference owner, FindingOrigin origin, ConcernContentRevision initial,
        ConcernContentRevision current, DateTimeOffset createdAt, DateTimeOffset updatedAt, EvidenceList<Note> notes)
    {
        Id = id; Owner = owner; Origin = origin; InitialContentRevision = initial; CurrentContentRevision = current;
        CreatedAt = createdAt; UpdatedAt = updatedAt; this.notes.AddRange(notes);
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
    /// <param name="id">The retained Finding identity.</param>
    /// <param name="owner">The retained owner.</param>
    /// <param name="sourceFlagId">The original accepted Flag, or null for direct creation.</param>
    /// <param name="initial">The original immutable content revision.</param>
    /// <param name="current">The current immutable content revision in the same repository.</param>
    /// <param name="createdAt">The original creation time and offset.</param>
    /// <param name="updatedAt">The last transition time and offset, no earlier than creation.</param>
    /// <param name="notes">The complete retained note inventory, without null entries or duplicate identities.</param>
    /// <returns>Validated replacement state. Supplied times and provenance remain unchanged.</returns>
    /// <exception cref="ArgumentNullException">A required reference or the note inventory is null.</exception>
    /// <exception cref="ArgumentException">Content scope or revision identity conflicts, or a note crosses ownership or lifetime bounds.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The update time precedes creation.</exception>
    public static Finding Rehydrate(FindingId id, OwnerReference owner, FlagId? sourceFlagId,
        ConcernContentRevision initial, ConcernContentRevision current, DateTimeOffset createdAt,
        DateTimeOffset updatedAt, IReadOnlyList<Note> notes)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(notes);
        DomainGuard.SameRepository(initial.Reference.Scope, current.Reference.Scope);
        DomainGuard.Chronology(updatedAt, createdAt, nameof(updatedAt));
        if (initial.Reference == current.Reference && !initial.HasSameContent(current))
        {
            throw new ArgumentException("A revision identity cannot refer to different evidence.", nameof(current));
        }

        var retained = new EvidenceList<Note>(notes);
        if (retained.Any(note => note.FindingId != id || note.CreatedAt < createdAt || note.UpdatedAt > updatedAt))
        {
            throw new ArgumentException("A Note must belong to the Finding and fit its lifetime.", nameof(notes));
        }

        if (retained.Select(note => note.Id).Distinct().Count() != retained.Count)
        {
            throw new ArgumentException("Note identities must be unique within the Finding.", nameof(notes));
        }

        FindingOrigin origin = sourceFlagId is null ? FindingOrigin.Direct : FindingOrigin.FromAcceptedFlag(sourceFlagId);
        return new(id, owner, origin, initial, current, createdAt, updatedAt, retained);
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
            if (!content.HasSameContent(CurrentContentRevision))
            {
                throw new ArgumentException("A revision identity cannot be rewritten.", nameof(content));
            }

            return this;
        }
        if (content.Reference == InitialContentRevision.Reference)
        {
            throw new ArgumentException("A later edit requires a new revision identity.", nameof(content));
        }

        return new(Id, Owner, Origin, InitialContentRevision, content, CreatedAt, updatedAt, Notes);
    }

    /// <summary>
    /// Restores a persisted annotation for validation when rehydrating its Finding.
    /// </summary>
    /// <param name="findingId">The retained owner identity.</param>
    /// <param name="id">The retained note identity within that Finding.</param>
    /// <param name="body">Nonblank original text, retained verbatim.</param>
    /// <param name="createdAt">The original creation time and offset.</param>
    /// <param name="updatedAt">The original edit time and offset, no earlier than creation.</param>
    /// <param name="placement">The retained placement, or null for an unplaced note.</param>
    /// <returns>A note for subsequent ownership and lifetime validation by <see cref="Rehydrate"/>.</returns>
    /// <exception cref="ArgumentNullException">An identity or body is null.</exception>
    /// <exception cref="ArgumentException">The body is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The edit time precedes creation.</exception>
    public static Note RestoreNote(FindingId findingId, NoteId id, string body, DateTimeOffset createdAt,
        DateTimeOffset updatedAt, CodeReference? placement) =>
        new(id, findingId, body, createdAt, updatedAt, placement);

    /// <summary>
    /// Adds an annotation with an identity unique within this Finding.
    /// </summary>
    /// <param name="id">A new non-null note identity within this Finding.</param>
    /// <param name="body">Nonblank authored text, retained verbatim.</param>
    /// <param name="at">The transition time, no earlier than the last Finding transition.</param>
    /// <param name="placement">An optional source placement, admitted by the caller.</param>
    /// <returns>A new Finding with the appended note and updated transition time.</returns>
    /// <exception cref="ArgumentException">The note identity is already in use or the body is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The change precedes the last Finding transition.</exception>
    public Finding AddNote(NoteId id, string body, DateTimeOffset at, CodeReference? placement = null)
    {
        DomainGuard.Chronology(at, UpdatedAt, nameof(at));
        if (Notes.Any(note => note.Id == id))
        {
            throw new ArgumentException("A Note already uses this identity.", nameof(id));
        }

        return WithNotes(Notes.Append(new Note(id, Id, body, at, placement)), at);
    }

    /// <summary>
    /// Edits a Note body while preserving its source placement.
    /// </summary>
    /// <param name="id">The identity of an owned note.</param>
    /// <param name="body">Nonblank replacement text.</param>
    /// <param name="at">The transition time, no earlier than the last Finding transition.</param>
    /// <returns>A new Finding with the revised note. Content revisions remain unchanged.</returns>
    /// <exception cref="ArgumentException">The note is not owned or the identity or body is absent.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The time precedes the last Finding transition.</exception>
    public Finding EditNote(NoteId id, string body, DateTimeOffset at)
    {
        Note note = GetNote(id);
        return EditNote(id, body, at, note.Placement);
    }

    /// <summary>
    /// Edits a Note body and replaces its placement. Null clears the placement.
    /// </summary>
    /// <param name="id">The identity of an owned note.</param>
    /// <param name="body">Nonblank replacement text.</param>
    /// <param name="at">The transition time, no earlier than the last Finding transition.</param>
    /// <param name="placement">The replacement source placement, or null to clear it.</param>
    /// <returns>A new Finding with the revised note and updated transition time.</returns>
    /// <exception cref="ArgumentException">The note is not owned or the identity or body is absent.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The time precedes the last Finding transition.</exception>
    public Finding EditNote(NoteId id, string body, DateTimeOffset at, CodeReference? placement)
    {
        DomainGuard.Chronology(at, UpdatedAt, nameof(at));
        Note note = GetNote(id);
        Note edited = note.Revise(body, at, placement);
        return WithNotes(Notes.Select(item => item.Id == id ? edited : item), at);
    }

    /// <summary>
    /// Removes an annotation from its owner.
    /// </summary>
    /// <param name="id">The non-null identity of an owned note.</param>
    /// <param name="at">The transition time, no earlier than the last Finding transition.</param>
    /// <returns>A new Finding without the note. Removal is not an idempotent replay.</returns>
    /// <exception cref="ArgumentException">The note identity is absent or not owned by this Finding.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The time precedes the last Finding transition.</exception>
    public Finding RemoveNote(NoteId id, DateTimeOffset at)
    {
        DomainGuard.Chronology(at, UpdatedAt, nameof(at));
        _ = GetNote(id);
        return WithNotes(Notes.Where(note => note.Id != id), at);
    }

    private Note GetNote(NoteId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return Notes.FirstOrDefault(note => note.Id == id)
            ?? throw new ArgumentException("The Finding does not own this Note.", nameof(id));
    }

    private Finding WithNotes(IEnumerable<Note> notes, DateTimeOffset at) =>
        new(Id, Owner, Origin, InitialContentRevision, CurrentContentRevision, CreatedAt, at, new(notes));
}
