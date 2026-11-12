using Epic.Reviews;
using Epic.Workspace.Catalog.Data.Sql;
using System.Security.Cryptography;
using System.Text.Json;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.PullRequests;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using DomainFinding = Epic.Reviews.Domain.Finding;
using Finding = Epic.Reviews.Finding;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Serializes admission with SQLite's writer lock so replay works across host processes.
/// </summary>
internal sealed partial class SqliteFindingStorageService(IDbContextFactory<ReviewsDbContext> factory) : IFindingStorageService, IFlagRegistrationStorageService
{
    private static readonly JsonSerializerOptions FingerprintJson = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    /// <inheritdoc/>
    public ValueTask<Finding> RegisterAsync(FindingRegistration request, CancellationToken cancellationToken) => ExecuteAsync(async db =>
    {
        var key = request.OperationKey.Value;
        var revision = request.Revision;
        var fingerprint = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 1, Owner = request.Owner.Value, Repository = revision.Reference.Scope.RepositoryKey.Value,
            request.RepositoryId, Revision = revision.Reference.RevisionId.Value, revision.Digest,
            PullRequest = request.PullRequest is { } pull ? new { pull.TargetRepository, pull.Reference } : null
        }, FingerprintJson));
        await db.Database.OpenConnectionAsync(cancellationToken);
        using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        using var enlistment = db.Database.UseTransaction(transaction);
        var receipt = await db.Set<RegistrationReceiptRow>().Include(x => x.Finding.InitialContentRevision)
            .SingleOrDefaultAsync(x => x.OperationKey == key, cancellationToken);
        if (receipt is not null)
        {
            if (!receipt.RequestFingerprint.AsSpan().SequenceEqual(fingerprint))
                throw new ArgumentException("Operation key already belongs to different Finding content.");
            if (receipt.Finding.InitialContentRevision.Reference != revision.Reference || !receipt.Finding.InitialContentRevision.HasSameContent(revision)
                || receipt.Finding.Owner != request.Owner)
                throw new InvalidDataException("Registration receipt does not match the retained Finding.");
            return Summary(receipt.Finding, key, receipt.Finding.InitialContentRevision);
        }
        var now = DateTimeOffset.UtcNow;
        var finding = DomainFinding.CreateDirect(new(Guid.NewGuid().ToString("N")), request.Owner, revision, now);
        var repositoryId = ResolveRepository(db, request.RepositoryId, request.PullRequest, cancellationToken);
        await AddFindingAsync(db, finding, cancellationToken, repositoryId);
        if (request.PullRequest is { } observation)
            db.Entry(finding).Property("PullRequestId").CurrentValue = db.Entry(await ObservePullRequestAsync(db, repositoryId, observation, cancellationToken)).Property<string>("PullRequestId").CurrentValue;
        db.Add(new RegistrationReceiptRow
        {
            OperationKey = key, RequestFingerprint = fingerprint, FindingId = finding.Id,
            CommittedUtcTicks = now.UtcTicks, CommittedOffsetMinutes = (short)now.Offset.TotalMinutes
        });
        await db.SaveChangesAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        try { transaction.Commit(); }
        catch (Exception error) when (error is SqliteException or IOException)
        {
            throw new FindingStorageException(FindingStorageFailure.OutcomeUnknown, "Registration outcome is uncertain. Reconcile using the same operation key.", error);
        }
        return Summary(finding, key, revision);
    }, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<Finding?> GetAsync(string id, CancellationToken cancellationToken) => ExecuteAsync(async db =>
    {
        await db.Database.OpenConnectionAsync(cancellationToken);
        using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
        using var enlistment = db.Database.UseTransaction(transaction);
        var identity = new FindingId(id);
        var finding = await WithDetails(db).SingleOrDefaultAsync(x => x.Id == identity, cancellationToken);
        if (finding is null && id.StartsWith("FND-", StringComparison.OrdinalIgnoreCase) && long.TryParse(id.AsSpan(4), out var number))
        {
            var retained = await db.Set<FindingDisplayNumber>().SingleOrDefaultAsync(x => x.Number == number, cancellationToken);
            if (retained is not null) finding = await WithDetails(db).SingleAsync(x => x.Id == retained.FindingId, cancellationToken);
        }
        if (finding is null) return null;
        var validated = DomainFinding.Rehydrate(finding.Id, finding.Owner, finding.Origin.FlagId, finding.InitialContentRevision,
            finding.CurrentContentRevision, finding.CreatedAt, finding.UpdatedAt,
            finding.Notes.OrderBy(note => db.Entry(note).Property<int>("Ordinal").CurrentValue).ToArray());
        var receipt = await db.Set<RegistrationReceiptRow>().SingleOrDefaultAsync(x => x.FindingId == finding.Id, cancellationToken);
        var pullId = db.Entry(finding).Property<string?>("PullRequestId").CurrentValue;
        var pull = pullId is null ? null : await db.Set<PullRequest>().SingleAsync(x => EF.Property<string>(x, "PullRequestId") == pullId, cancellationToken);
        var result = Summary(validated, receipt?.OperationKey, validated.CurrentContentRevision) with
        {
            Detail = new(validated.Owner.Value, validated.Origin.FlagId is null ? "direct" : "accepted_flag", validated.Origin.FlagId?.Value,
                validated.UpdatedAt, Detail(validated.InitialContentRevision), Detail(validated.CurrentContentRevision),
                validated.Notes.Select(note => new NoteDetail(note.Id.Value, note.Body, note.CreatedAt, note.UpdatedAt,
                    note.Placement is { } placement ? CodeLocationPayload.FromDomain(placement) : null)).ToArray(),
                pull is null ? null : PullRequestPayload.FromDomain(pull))
        };
        await transaction.CommitAsync(cancellationToken);
        return result;
    }, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<Finding>> QueryAsync(string? text, CancellationToken cancellationToken) => ExecuteAsync<IReadOnlyList<Finding>>(async db =>
    {
        var term = string.Concat((text?.Trim() ?? "").Select(c => c is >= 'A' and <= 'Z' ? char.ToLowerInvariant(c) : c));
        var query = db.Set<DomainFinding>().AsNoTracking();
        if (term.Length != 0) query = query.Where(x => EF.Property<string>(x.CurrentContentRevision, "Title").ToLower().Contains(term)
            || EF.Property<string>(x.CurrentContentRevision, "ShortDescription").ToLower().Contains(term));
        var results = await (from x in query
            join receipt in db.Set<RegistrationReceiptRow>() on x.Id equals receipt.FindingId into receipts
            from receipt in receipts.DefaultIfEmpty()
            orderby x.CreatedAt descending, x.Id
            select new { x.Id, Title = EF.Property<string>(x.CurrentContentRevision, "Title"),
                Description = EF.Property<string>(x.CurrentContentRevision, "ShortDescription"), x.CreatedAt,
                Offset = EF.Property<short>(x, "CreatedOffsetMinutes"), Receipt = receipt == null ? null : receipt.OperationKey })
            .Take(100).ToListAsync(cancellationToken);
        return results.Select(x => new Finding(x.Id.Value, x.Receipt, x.Title, x.Description, x.CreatedAt.ToOffset(TimeSpan.FromMinutes(x.Offset)))).ToArray();
    }, cancellationToken);

    /// <summary>
    /// Saves the domain transition with EF's original version predicate.
    /// </summary>
    internal ValueTask<bool> ReviseAsync(string id, ConcernContentRevision revision, DateTimeOffset updatedAt, CancellationToken cancellationToken) => ExecuteAsync(async db =>
    {
        var identity = new FindingId(id);
        var finding = await WithDetails(db).SingleAsync(x => x.Id == identity, cancellationToken);
        var updated = finding.Revise(revision, updatedAt);
        if (ReferenceEquals(finding, updated)) return false;
        var entry = db.Entry(finding);
        var repositoryId = entry.Property<string>("RepositoryId").CurrentValue!;
        var version = entry.Property<long>("Version").CurrentValue;
        var current = await AdmitRevisionAsync(db, repositoryId, updated.CurrentContentRevision, cancellationToken);
        entry.CurrentValues.SetValues(updated);
        entry.Reference(x => x.CurrentContentRevision).CurrentValue = current;
        entry.Property("CurrentRevisionId").CurrentValue = current.Reference.RevisionId.Value;
        entry.Property<long>("Version").CurrentValue = checked(version + 1);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }, cancellationToken);

    private static string ResolveRepository(ReviewsDbContext db, Guid repositoryId, PullRequest? observation, CancellationToken token)
    {
        var id = repositoryId.ToString("D");
        var registration = SqliteWorkspaceCatalogQueryService.InContext(db).FindRepository(repositoryId, token);
        if (registration is null)
        {
            SqliteRepositoryReferenceRegistrationService.EnsureReference(db, id);
            return id;
        }
        if (observation is { } pull)
        {
            var hostedIdentities = registration.HostedRepositories.Select(remote => remote.Identity).ToArray();
            if (hostedIdentities.Length != 0 && !hostedIdentities.Any(identity => identity is not null && identity.Provider == pull.TargetRepository.Provider
                && identity.Organization == pull.TargetRepository.Organization && identity.NativeRepositoryId == pull.TargetRepository.NativeRepositoryId))
                throw new ArgumentException("The pull request target does not match this repository.", nameof(observation));
        }
        return id;
    }

    /// <summary>
    /// Preserves the latest observation for the repository-qualified pull request.
    /// </summary>
    internal static Task<PullRequest> ObservePullRequestAsync(ReviewsDbContext db, string repositoryId,
        PullRequest value, CancellationToken token) => PullRequestObservationWriter.StageAsync(db, repositoryId, value, token);

    /// <summary>
    /// Loads the evidence required to validate a retained aggregate.
    /// </summary>
    internal static IQueryable<DomainFinding> WithDetails(DbContext db) => db.Set<DomainFinding>()
        .Include(x => x.InitialContentRevision).Include(x => x.CurrentContentRevision);

    /// <summary>
    /// Stages the real aggregate and its shared immutable evidence in one context.
    /// </summary>
    internal static async Task<DomainFinding> AddFindingAsync(DbContext db, DomainFinding finding, CancellationToken token, string repositoryId)
    {
        var initial = await AdmitRevisionAsync(db, repositoryId, finding.InitialContentRevision, token);
        var current = finding.CurrentContentRevision.Reference == initial.Reference ? initial
            : await AdmitRevisionAsync(db, repositoryId, finding.CurrentContentRevision, token);
        var entry = db.Entry(finding);
        entry.Property("RepositoryId").CurrentValue = repositoryId;
        entry.Property("InitialRevisionId").CurrentValue = initial.Reference.RevisionId.Value;
        entry.Property("CurrentRevisionId").CurrentValue = current.Reference.RevisionId.Value;
        entry.Reference(x => x.InitialContentRevision).CurrentValue = initial;
        entry.Reference(x => x.CurrentContentRevision).CurrentValue = current;
        db.Add(finding);
        db.Add(new FindingDisplayNumber(finding.Id));
        return finding;
    }

    /// <summary>
    /// Shares a tracked revision only when its immutable evidence matches.
    /// </summary>
    internal static async Task<ConcernContentRevision> AdmitRevisionAsync(DbContext db, string repositoryId, ConcernContentRevision revision, CancellationToken token)
    {
        var id = revision.Reference.RevisionId.Value;
        var existing = await db.Set<ConcernContentRevision>().FindAsync([repositoryId, id], token);
        if (existing is not null)
        {
            if (!existing.HasSameContent(revision)) throw new ArgumentException("Revision identity already belongs to different evidence.");
            return existing;
        }
        var entry = db.Entry(revision);
        entry.Property("RepositoryId").CurrentValue = repositoryId;
        entry.Property("RevisionId").CurrentValue = id;
        db.Add(revision);
        return revision;
    }

    private static RevisionDetail Detail(ConcernContentRevision revision) => new(revision.Reference.Scope.RepositoryKey.Value,
        revision.Reference.RevisionId.Value, revision.SchemaVersion, revision.Digest, revision.Content.Title,
        revision.Content.ShortDescription, revision.Content.Severity.DisplayValue, EvidencePayload.FromContent(revision.Content),
        revision.GetReportBytes(), revision.BlockMetadata);

    private static Finding Summary(DomainFinding finding, string? key, ConcernContentRevision revision) =>
        new(finding.Id.Value, key, revision.Content.Title, revision.Content.ShortDescription, finding.CreatedAt);

    /// <summary>
    /// Runs a unit of work with the shared Findings storage error mapping.
    /// </summary>
    internal async ValueTask<T> ExecuteAsync<T>(Func<ReviewsDbContext, Task<T>> action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            await using var db = await factory.CreateDbContextAsync(token);
            return await action(db);
        }
        catch (DbUpdateConcurrencyException error)
        {
            throw new FindingStorageException(FindingStorageFailure.Conflict, "Findings update conflicts with a newer version.", error);
        }
        catch (Exception error) when (error is SqliteException or DbUpdateException or IOException or InvalidDataException or JsonException)
        {
            throw new FindingStorageException(FindingStorageFailure.Unavailable, "Findings storage is unavailable or contains invalid data.", error);
        }
    }
}
