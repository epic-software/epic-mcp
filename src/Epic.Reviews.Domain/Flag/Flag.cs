using Epic.Reviews.Domain.Base;

namespace Epic.Reviews.Domain.Flag;

/// <summary>
/// Keeps an observation addressable after its terminal accepted or dismissed verdict.
/// </summary>
/// <remarks>
/// Immutable and safe for concurrent reads. Replacement states require application concurrency control.
/// Acceptance produces a local transaction intent, not persistence or external publication.
/// </remarks>
public sealed class Flag
{
    /// <summary>
    /// Preserves observation identity independently of Finding identity.
    /// </summary>
    public FlagId Id { get; }
    /// <summary>
    /// Retains opaque ownership without assuming an owner schema.
    /// </summary>
    public OwnerReference Owner { get; }

    /// <summary>
    /// Exposes the repository that admits this Flag's evidence.
    /// </summary>
    public RepositoryKey Repository => DraftContentRevisionId.Scope.RepositoryKey;

    /// <summary>
    /// Restricts editing to Raised and preserves terminal verdicts.
    /// </summary>
    public FlagState State { get; }
    /// <summary>
    /// References authored content independently of workflow history.
    /// </summary>
    public ConcernContentRevision DraftContentRevision { get; }
    /// <summary>
    /// Provides the repository-qualified content identity.
    /// </summary>
    public RevisionReference DraftContentRevisionId => DraftContentRevision.Reference;
    /// <summary>
    /// Preserves original raising time and offset.
    /// </summary>
    public DateTimeOffset RaisedAt { get; }
    /// <summary>
    /// Preserves raising attribution without inferring Reporter.
    /// </summary>
    public string RaisedBy { get; }

    /// <summary>
    /// Retains the reviewed source. Older Flags may predate source recording.
    /// </summary>
    public FlagSource? Source { get; private set; }
    /// <summary>
    /// Retains decision provenance only after a terminal verdict.
    /// </summary>
    public FlagDecision? Decision { get; }

    private Flag(FlagId id, OwnerReference owner, ConcernContentRevision content, DateTimeOffset raisedAt,
        string raisedBy, FlagSource? source, FlagState state, FlagDecision? decision)
    {
        Id = id;
        Owner = owner;
        DraftContentRevision = content;
        RaisedAt = raisedAt;
        RaisedBy = raisedBy;
        Source = source;
        State = state;
        Decision = decision;
    }

    /// <summary>
    /// Validates retained state without replaying the raising and decision transitions.
    /// </summary>
    /// <param name="id">The retained Flag identity.</param>
    /// <param name="owner">The retained owner.</param>
    /// <param name="content">The retained evidence revision, already verified by the caller.</param>
    /// <param name="raisedAt">The original raising time and offset.</param>
    /// <param name="raisedBy">Nonblank original raising attribution.</param>
    /// <param name="source">Original source, or null for a Flag that predates source recording.</param>
    /// <param name="state">The retained state.</param>
    /// <param name="operationKey">The original decision operation key, or null while the Flag is Raised.</param>
    /// <param name="decidedBy">Nonblank original decision attribution, or null while the Flag is Raised.</param>
    /// <param name="decidedAt">The original decision time and offset, or null while the Flag is Raised.</param>
    /// <param name="findingId">The Finding that acceptance established, or null for Raised and Dismissed.</param>
    /// <param name="reason">The retained dismissal reason, or null.</param>
    /// <returns>Validated state with the supplied provenance unchanged.</returns>
    /// <exception cref="ArgumentNullException">A required reference is null.</exception>
    /// <exception cref="ReviewRuleException">
    /// Raising or required decision attribution is missing or blank, the state is undefined, a Raised Flag carries
    /// decision data, a terminal Flag lacks it, an Accepted Flag has no Finding, or a Dismissed Flag has one.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">The decision precedes raising.</exception>
    public static Flag Rehydrate(FlagId id, OwnerReference owner, ConcernContentRevision content, DateTimeOffset raisedAt,
        string raisedBy, FlagSource? source, FlagState state, OperationKey? operationKey, string? decidedBy, DateTimeOffset? decidedAt,
        FindingId? findingId, string? reason)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(content);
        DomainGuard.Text(raisedBy, nameof(raisedBy));
        if (state == FlagState.Raised)
        {
            if (operationKey is not null || decidedBy is not null || decidedAt is not null || findingId is not null || reason is not null)
            {
                throw new ReviewRuleException("A Raised Flag cannot carry a decision.", nameof(state));
            }

            return new(id, owner, content, raisedAt, raisedBy, source, state, null);
        }

        if (state is not (FlagState.Accepted or FlagState.Dismissed))
        {
            throw new ReviewRuleException("The Flag state is not defined.", nameof(state));
        }

        if (operationKey is null || decidedAt is not { } decided)
        {
            throw new ReviewRuleException("A terminal Flag requires its decision.", nameof(state));
        }

        DomainGuard.Text(decidedBy!, nameof(decidedBy));
        DomainGuard.Chronology(decided, raisedAt, nameof(decidedAt));
        if ((state == FlagState.Accepted) != (findingId is not null))
        {
            throw new ReviewRuleException("Only an Accepted Flag references a Finding.", nameof(findingId));
        }

        var decision = new FlagDecision(operationKey, decidedBy!, decided, findingId,
            findingId is null ? null : content.Reference, reason);
        return new(id, owner, content, raisedAt, raisedBy, source, state, decision);
    }

    /// <summary>
    /// Establishes an editable observation without fabricating Reporter attribution.
    /// </summary>
    /// <param name="id">Stable caller-assigned Flag identity.</param>
    /// <param name="owner">Opaque ownership key.</param>
    /// <param name="content">Already admitted immutable evidence.</param>
    /// <param name="raisedAt">Original raising time and offset.</param>
    /// <param name="raisedBy">Nonblank explicit raising attribution; not authenticated by this library.</param>
    /// <param name="source">Branch and commit under review.</param>
    /// <returns>A Raised observation without a decision.</returns>
    /// <exception cref="ArgumentNullException">The identity, owner, content or source is null.</exception>
    /// <exception cref="ReviewRuleException">Raising attribution is missing or blank.</exception>
    public static Flag Raise(FlagId id, OwnerReference owner, ConcernContentRevision content, DateTimeOffset raisedAt, string raisedBy, FlagSource source)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(source);
        return new(id, owner, content, raisedAt, DomainGuard.Text(raisedBy, nameof(raisedBy)), source, FlagState.Raised, null);
    }

    /// <summary>
    /// Qualifies the source of a newly raised Flag with a verified repository before registration persists it.
    /// </summary>
    /// <exception cref="ArgumentNullException">The verified repository is null.</exception>
    /// <exception cref="InvalidOperationException">The Flag has a verdict, lacks a local source, or already has a hosted source.</exception>
    public Flag WithVerifiedHostedRepository(FlagHostedRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (State != FlagState.Raised || Source is not { HostedRepository: null } source)
        {
            throw new InvalidOperationException("Only a raised Flag with an unqualified local source can retain hosted provenance.");
        }

        // Copy the admitted observation so qualification preserves every field and leaves the original immutable.
        var qualified = (Flag)MemberwiseClone();
        qualified.Source = source.WithHostedRepository(repository);
        return qualified;
    }

    /// <summary>
    /// Replaces draft evidence while preserving observation identity and raising provenance.
    /// </summary>
    /// <param name="content">Immutable replacement in the same repository.</param>
    /// <returns>Replacement Raised state; identical current content returns this instance.</returns>
    /// <exception cref="InvalidOperationException">A terminal verdict already exists.</exception>
    /// <exception cref="ArgumentNullException">Content is null.</exception>
    /// <exception cref="ReviewRuleException">Content crosses repository scope or rewrites a revision identity.</exception>
    public Flag Revise(ConcernContentRevision content)
    {
        if (State != FlagState.Raised)
        {
            throw new InvalidOperationException("Terminal Flag content cannot change.");
        }

        ArgumentNullException.ThrowIfNull(content);
        DomainGuard.SameRepository(DraftContentRevision.Reference.Scope, content.Reference.Scope);
        if (content.Reference == DraftContentRevision.Reference)
        {
            if (!content.HasSameContent(DraftContentRevision))
            {
                throw new ReviewRuleException("A revision identity cannot be rewritten.", nameof(content));
            }

            return this;
        }
        return new(Id, Owner, content, RaisedAt, RaisedBy, Source, State, null);
    }

    /// <summary>
    /// Pins one accepted revision and a distinct Finding identity in a single local result.
    /// </summary>
    /// <param name="findingId">Caller-assigned concern identity; it is not inferred from Flag text.</param>
    /// <param name="operationKey">Stable caller key; identical terminal replays must reuse it.</param>
    /// <param name="decidedBy">Explicit nonblank decision attribution.</param>
    /// <param name="decidedAt">Decision time and offset, no earlier than RaisedAt.</param>
    /// <returns>Accepted Flag and initial Finding creation intent sharing the exact revision instance.</returns>
    /// <exception cref="ArgumentNullException">The Finding identity or operation key is null.</exception>
    /// <exception cref="ReviewRuleException">Decision attribution is missing or blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Decision time precedes raising.</exception>
    /// <exception cref="InvalidOperationException">A different terminal decision or replay payload already exists.</exception>
    /// <remarks>O(1). Persist both outputs and the operation receipt atomically. A failed provider publication cannot undo this local decision.</remarks>
    public FlagAcceptance Accept(FindingId findingId, OperationKey operationKey, string decidedBy, DateTimeOffset decidedAt)
    {
        ArgumentNullException.ThrowIfNull(findingId);
        ArgumentNullException.ThrowIfNull(operationKey);
        DomainGuard.Text(decidedBy, nameof(decidedBy));
        DomainGuard.Chronology(decidedAt, RaisedAt, nameof(decidedAt));
        var decision = new FlagDecision(operationKey, decidedBy, decidedAt, findingId, DraftContentRevisionId, null);
        if (State != FlagState.Raised && (State != FlagState.Accepted || Decision != decision))
        {
            throw new InvalidOperationException("The Flag already has a different terminal decision.");
        }

        Flag accepted = State == FlagState.Accepted ? this : new Flag(Id, Owner, DraftContentRevision, RaisedAt, RaisedBy, Source, FlagState.Accepted, decision);
        return new(accepted, Finding.FromAcceptedFlag(findingId, Owner, Id, DraftContentRevision, accepted.Decision!.DecidedAt));
    }

    /// <summary>
    /// Ends observation review without creating a Finding or discarding its evidence.
    /// </summary>
    /// <param name="operationKey">Stable caller operation key.</param>
    /// <param name="decidedBy">Explicit nonblank decision attribution.</param>
    /// <param name="decidedAt">Decision time and offset, no earlier than RaisedAt.</param>
    /// <param name="reason">Optional exact reason; no mandatory-reason policy is inferred.</param>
    /// <returns>Dismissed state, or this instance for an identical terminal replay.</returns>
    /// <exception cref="ArgumentNullException">The operation key is null.</exception>
    /// <exception cref="ReviewRuleException">Decision attribution is missing or blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Decision time precedes raising.</exception>
    /// <exception cref="InvalidOperationException">A different terminal decision or replay payload already exists.</exception>
    public Flag Dismiss(OperationKey operationKey, string decidedBy, DateTimeOffset decidedAt, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(operationKey);
        DomainGuard.Text(decidedBy, nameof(decidedBy));
        DomainGuard.Chronology(decidedAt, RaisedAt, nameof(decidedAt));
        var decision = new FlagDecision(operationKey, decidedBy, decidedAt, null, null, reason);
        if (State != FlagState.Raised)
        {
            if (State == FlagState.Dismissed && Decision == decision)
            {
                return this;
            }

            throw new InvalidOperationException("The Flag already has a different terminal decision.");
        }
        return new(Id, Owner, DraftContentRevision, RaisedAt, RaisedBy, Source, FlagState.Dismissed, decision);
    }
}
