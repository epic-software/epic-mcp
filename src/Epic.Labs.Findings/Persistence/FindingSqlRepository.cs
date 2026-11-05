using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using System.Security.Cryptography;
using System.Text.Json;
using Epic.Domain.Reviews;
using Epic.Domain.Reviews.Base;
using Epic.Domain.Reviews.PullRequest;
using Epic.Labs.Findings;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using DomainFinding = Epic.Domain.Reviews.Finding;
using Finding = Epic.Labs.Findings.Finding;

namespace Epic.Labs.Findings.Persistence;

/// <summary>
/// Serializes admission with SQLite's writer lock so replay works across host processes.
/// </summary>
internal sealed class FindingSqlRepository(IDbContextFactory<EpicDbContext> factory) : IFindingRepository
{
    /// <inheritdoc/>
    public ValueTask<Finding> RegisterAsync(FindingRegistration request, CancellationToken cancellationToken) =>
        ExecuteAsync(async db =>
        {
            var key = request.OperationKey.Value;
            var revision = request.Revision;
            var fingerprint = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Version = 1,
                Owner = request.Owner.Value,
                Repository = revision.Reference.Scope.RepositoryKey.Value,
                request.RepositoryId,
                Revision = revision.Reference.RevisionId.Value,
                revision.Digest,
                PullRequest = request.PullRequest is { } pull ? new { pull.TargetRepository, pull.Reference } : null
            }, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }));

            await db.Database.OpenConnectionAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
            using var enlistment = db.Database.UseTransaction(transaction);
            var receipt = await db.Set<RegistrationReceiptRow>().AsNoTracking().Include(x => x.Finding.InitialRevision)
                .SingleOrDefaultAsync(x => x.OperationKey == key, cancellationToken);
            if (receipt is not null)
            {
                if (!receipt.RequestFingerprint.AsSpan().SequenceEqual(fingerprint))
                    throw new ArgumentException("Operation key already belongs to different Finding content.");
                var retained = ReadRevision(receipt.Finding.InitialRevision);
                if (retained.Reference != revision.Reference || !retained.HasSameContent(revision) ||
                    receipt.Finding.OwnerReference != request.Owner.Value)
                    throw new InvalidDataException("Registration receipt does not match the retained Finding.");
                return Summary(receipt.Finding, key, receipt.Finding.InitialRevision);
            }

            var now = DateTimeOffset.UtcNow;
            var finding = DomainFinding.CreateDirect(new(Guid.NewGuid().ToString("N")), request.Owner, revision, now);
            var repositoryId = await ResolveRepositoryAsync(db, request.RepositoryId, request.PullRequest, cancellationToken);
            var row = await AddFindingAsync(db, finding, cancellationToken, repositoryId);
            if (request.PullRequest is { } observation)
                row.PullRequest = await ObservePullRequestAsync(db, repositoryId, observation, cancellationToken);
            db.Add(new RegistrationReceiptRow
            {
                OperationKey = key,
                RequestFingerprint = fingerprint,
                FindingId = row.FindingId,
                CommittedUtcTicks = now.UtcTicks,
                CommittedOffsetMinutes = (short)now.Offset.TotalMinutes
            });
            await db.SaveChangesAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                transaction.Commit();
            }
            catch (Exception error) when (error is SqliteException or IOException)
            {
                throw new FindingStorageException(FindingStorageFailure.OutcomeUnknown, "Registration outcome is uncertain. Reconcile using the same operation key.", error);
            }

            return new Finding(row.FindingId, key, revision.Content.Title, revision.Content.ShortDescription, now);
        }, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<Finding?> GetAsync(string id, CancellationToken cancellationToken) => ExecuteAsync(async db =>
    {
        var row = await WithDetails(db).AsNoTracking().SingleOrDefaultAsync(x => x.FindingId == id, cancellationToken);
        if (row is null && id.StartsWith("FND-", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(id.AsSpan(4), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number))
        {
            var retainedId = await FindingDisplayNumber.Query(db).Where(x => x.Number == number)
                .Select(x => x.FindingId).SingleOrDefaultAsync(cancellationToken);
            if (retainedId is not null)
                row = await WithDetails(db).AsNoTracking().SingleAsync(x => x.FindingId == retainedId, cancellationToken);
        }
        if (row is null) return null;
        var finding = Rehydrate(row);
        return Summary(row, row.Receipt?.OperationKey, row.CurrentRevision) with
        {
            Detail = new(finding.Owner.Value, row.FlagDecision is null ? "direct" : "accepted_flag", finding.Origin.FlagId?.Value, finding.UpdatedAt,
                Detail(finding.InitialContentRevision), Detail(finding.CurrentContentRevision),
                finding.Notes.Select(note => new NoteDetail(note.Id.Value, note.Body, note.CreatedAt, note.UpdatedAt,
                    note.Placement is { } placement ? CodeLocationPayload.FromDomain(placement) : null)).ToArray(), row.PullRequest)
        };
    }, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<Finding>> QueryAsync(string? text, CancellationToken cancellationToken) =>
        ExecuteAsync<IReadOnlyList<Finding>>(async db =>
        {
            var search = text?.Trim() ?? "";
            var term = string.Concat(search.Select(c => c is >= 'A' and <= 'Z' ? char.ToLowerInvariant(c) : c));
            var query = db.Set<FindingRow>().AsNoTracking();
            if (search.Length != 0)
                query = query.Where(x => x.CurrentRevision.Title.ToLower().Contains(term) ||
                    x.CurrentRevision.ShortDescription.ToLower().Contains(term));
            var results = await query.OrderByDescending(x => x.CreatedUtcTicks).ThenBy(x => x.FindingId).Take(100)
                .Select(x => new { x.FindingId, OperationKey = x.Receipt == null ? null : x.Receipt.OperationKey,
                    x.CurrentRevision.Title, x.CurrentRevision.ShortDescription, x.CreatedUtcTicks, x.CreatedOffsetMinutes })
                .ToListAsync(cancellationToken);
            return results.Select(x => new Finding(x.FindingId, x.OperationKey, x.Title, x.ShortDescription,
                At(x.CreatedUtcTicks, x.CreatedOffsetMinutes))).ToArray();
        }, cancellationToken);

    /// <summary>
    /// Advances current evidence using EF's version predicate to reject a stale writer.
    /// </summary>
    internal ValueTask<bool> ReviseAsync(string id, ConcernContentRevision revision, DateTimeOffset updatedAt,
        CancellationToken cancellationToken) => ExecuteAsync(async db =>
    {
        var row = await WithDetails(db).SingleAsync(x => x.FindingId == id, cancellationToken);
        var finding = Rehydrate(row);
        var updated = finding.Revise(revision, updatedAt);
        if (ReferenceEquals(finding, updated))
            return false;

        await AdmitRevisionAsync(db, row.RepositoryId, updated.CurrentContentRevision, cancellationToken);
        row.CurrentRevisionId = updated.CurrentContentRevisionId.RevisionId.Value;
        row.UpdatedUtcTicks = updated.UpdatedAt.UtcTicks;
        row.UpdatedOffsetMinutes = (short)updated.UpdatedAt.Offset.TotalMinutes;
        row.Version = checked(row.Version + 1);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }, cancellationToken);

    private static async Task<string> ResolveRepositoryAsync(EpicDbContext db, Guid repositoryId,
        PullRequest? observation, CancellationToken token)
    {
        var id = repositoryId.ToString("D");
        if (!await db.Set<RepositoryRow>().AnyAsync(row => row.RepositoryId == id, token))
        {
            db.Add(new RepositoryRow { RepositoryId = id, OrganizationId = Guid.Empty.ToString("D"), Origin = "Unknown" });
            return id;
        }

        if (observation is { } pull)
        {
            var target = pull.TargetRepository;
            var provider = target.Provider switch { "ado" => "AzureDevOps", "github" => "GitHub", _ => target.Provider };
            var organization = target.Organization.TrimEnd('/');
            var remote = await db.Database.SqlQuery<int>($"""
                SELECT CASE WHEN EXISTS (
                    SELECT 1 FROM RepositoryRemotes m JOIN ProviderConnections p ON p.ConnectionId = m.ConnectionId
                    WHERE m.RepositoryId = {id} AND p.Provider = {provider}
                        AND rtrim(p.ServiceUrl, '/') = {organization} COLLATE NOCASE
                        AND json_extract(m.RepositoryLocator, '$.repository') = {target.NativeRepositoryId}
                ) OR NOT EXISTS (
                    SELECT 1 FROM RepositoryRemotes WHERE RepositoryId = {id} AND ConnectionId IS NOT NULL
                ) THEN 1 ELSE 0 END AS Value
                """).SingleAsync(token);
            if (remote == 0)
                throw new ArgumentException("The pull request target does not match this repository.", nameof(observation));
        }

        return id;
    }

    /// <summary>Preserves the latest observation for the repository-qualified pull request.</summary>
    internal static async Task<PullRequest> ObservePullRequestAsync(EpicDbContext db, string repositoryId,
        PullRequest value, CancellationToken token)
    {
        var retained = await db.Set<PullRequest>().SingleOrDefaultAsync(row =>
            EF.Property<string>(row, PullRequestConfiguration.RepositoryId) == repositoryId &&
            EF.Property<string>(row, PullRequestConfiguration.ProviderPrKey) == value.Reference, token);
        if (retained is not null)
        {
            retained.ApplyObservation(value);
            return retained;
        }

        var entry = db.Entry(value);
        entry.Property(PullRequestConfiguration.RepositoryId).CurrentValue = repositoryId;
        entry.Property(PullRequestConfiguration.ProviderPrKey).CurrentValue = value.Reference;
        entry.Property(PullRequestConfiguration.PullRequestId).CurrentValue = Guid.NewGuid().ToString("D");
        db.Add(value);
        return value;
    }

    private static IQueryable<FindingRow> WithDetails(EpicDbContext db) => db.Set<FindingRow>()
        .Include(x => x.Receipt).Include(x => x.FlagDecision).Include(x => x.InitialRevision).Include(x => x.CurrentRevision).Include(x => x.Notes).Include(x => x.PullRequest);

    /// <summary>
    /// Stages the complete Finding state for the caller's unit of work.
    /// </summary>
    internal static async Task<FindingRow> AddFindingAsync(EpicDbContext db, DomainFinding finding, CancellationToken token, string repositoryId)
    {
        var initial = finding.InitialContentRevision;
        var current = finding.CurrentContentRevision;
        await AdmitRevisionAsync(db, repositoryId, initial, token);
        if (current.Reference != initial.Reference)
            await AdmitRevisionAsync(db, repositoryId, current, token);

        var row = new FindingRow
        {
            FindingId = finding.Id.Value,
            OwnerReference = finding.Owner.Value,
            RepositoryId = repositoryId,
            InitialRevisionId = initial.Reference.RevisionId.Value,
            CurrentRevisionId = current.Reference.RevisionId.Value,
            CreatedUtcTicks = finding.CreatedAt.UtcTicks,
            UpdatedUtcTicks = finding.UpdatedAt.UtcTicks,
            CreatedOffsetMinutes = (short)finding.CreatedAt.Offset.TotalMinutes,
            UpdatedOffsetMinutes = (short)finding.UpdatedAt.Offset.TotalMinutes
        };
        for (var ordinal = 0; ordinal < finding.Notes.Count; ordinal++)
        {
            var note = finding.Notes[ordinal];
            row.Notes.Add(new NoteRow
            {
                FindingId = row.FindingId,
                Ordinal = ordinal,
                NoteId = note.Id.Value,
                Body = note.Body,
                CreatedAt = note.CreatedAt,
                UpdatedAt = note.UpdatedAt,
                PlacementJson = note.Placement is { } placement
                    ? JsonSerializer.Serialize(CodeLocationPayload.FromDomain(placement), JsonSerializerOptions.Web) : null
            });
        }

        db.Add(row);
        db.Add(new FindingDisplayNumber(row.FindingId));
        return row;
    }

    /// <summary>Stages immutable evidence or verifies that its retained identity has the same content.</summary>
    internal static async Task AdmitRevisionAsync(EpicDbContext db, string repositoryId, ConcernContentRevision revision, CancellationToken token)
    {
        var reference = revision.Reference;
        var existing = await db.Set<RevisionRow>().FindAsync([repositoryId, reference.RevisionId.Value], token);
        if (existing is not null)
        {
            if (!ReadRevision(existing).HasSameContent(revision))
                throw new ArgumentException("Revision identity already belongs to different evidence.");
            return;
        }

        db.Add(new RevisionRow
        {
            RepositoryId = repositoryId,
            RepositoryKey = reference.Scope.RepositoryKey.Value,
            RevisionId = reference.RevisionId.Value,
            EvidenceSchemaVersion = revision.SchemaVersion,
            Title = revision.Content.Title,
            ShortDescription = revision.Content.ShortDescription,
            Severity = revision.Content.Severity.Value,
            EvidencePayloadJson = JsonSerializer.SerializeToUtf8Bytes(new StoredEvidence(1, EvidencePayloadV1.FromContent(revision.Content)), JsonSerializerOptions.Web),
            ReportBytes = revision.GetReportBytes(),
            BlockMetadata = revision.BlockMetadata,
            DigestSha256 = revision.Digest
        });
    }

    /// <summary>Reads the persisted evidence envelope without loading the report.</summary>
    internal static EvidencePayloadV1 ReadEvidence(byte[] payload) =>
        JsonSerializer.Deserialize<StoredEvidence>(payload, JsonSerializerOptions.Web) is { Version: 1, Payload: not null } evidence
            ? evidence.Payload
            : throw new InvalidDataException("Missing or unsupported evidence payload.");

    /// <summary>Rehydrates a revision and verifies the retained evidence digest.</summary>
    internal static ConcernContentRevision ReadRevision(RevisionRow row)
    {
        var evidence = ReadEvidence(row.EvidencePayloadJson);
        ConcernContentRevision revision;
        try
        {
            revision = new(new(new(new(row.RepositoryKey)), new(row.RevisionId)), row.EvidenceSchemaVersion,
                evidence.ToContent(row.Title, row.ShortDescription, row.Severity), row.ReportBytes, row.BlockMetadata);
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("Stored revision violates the evidence contract.", error);
        }
        if (row.DigestSha256 != revision.Digest)
            throw new InvalidDataException("Stored revision digest differs from retained evidence.");
        return revision;
    }

    private static DomainFinding Rehydrate(FindingRow row) => DomainFinding.Rehydrate(new(row.FindingId), new(row.OwnerReference),
        row.FlagDecision is { } decision ? new(decision.FlagId) : null,
        ReadRevision(row.InitialRevision), ReadRevision(row.CurrentRevision), At(row.CreatedUtcTicks, row.CreatedOffsetMinutes),
        At(row.UpdatedUtcTicks, row.UpdatedOffsetMinutes),
        row.Notes.OrderBy(x => x.Ordinal).Select(ReadNote).ToArray());

    private static Note ReadNote(NoteRow row)
    {
        var placement = row.PlacementJson is null ? null :
            (JsonSerializer.Deserialize<CodeLocationPayload>(row.PlacementJson, JsonSerializerOptions.Web)
                ?? throw new InvalidDataException("Stored Note placement is invalid.")).ToDomain();
        return DomainFinding.RestoreNote(new(row.FindingId), new(row.NoteId), row.Body, row.CreatedAt, row.UpdatedAt, placement);
    }

    private static RevisionDetail Detail(ConcernContentRevision revision) => new(revision.Reference.Scope.RepositoryKey.Value,
        revision.Reference.RevisionId.Value, revision.SchemaVersion, revision.Digest, revision.Content.Title,
        revision.Content.ShortDescription, revision.Content.Severity.Value, EvidencePayloadV1.FromContent(revision.Content),
        revision.GetReportBytes(), revision.BlockMetadata);

    private static Finding Summary(FindingRow row, string? key, RevisionRow revision) =>
        new(row.FindingId, key, revision.Title, revision.ShortDescription, At(row.CreatedUtcTicks, row.CreatedOffsetMinutes));

    private static DateTimeOffset At(long utcTicks, short offsetMinutes) =>
        new DateTimeOffset(utcTicks, TimeSpan.Zero).ToOffset(TimeSpan.FromMinutes(offsetMinutes));

    private sealed record StoredEvidence(int Version, EvidencePayloadV1 Payload);

    /// <summary>Runs a unit of work with the shared Findings storage error mapping.</summary>
    internal async ValueTask<T> ExecuteAsync<T>(Func<EpicDbContext, Task<T>> action, CancellationToken token)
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
