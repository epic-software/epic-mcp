using System.Security.Cryptography;
using System.Text.Json;
using Epic.Domain.Reviews;
using Epic.Domain.Reviews.Base;
using Epic.Domain.Reviews.PullRequest;
using Epic.Labs.Findings.Persistence;
using Epic.Mcp;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ModelContextProtocol;
using DomainFinding = Epic.Domain.Reviews.Finding;

namespace Epic.Labs.Findings;

/// <summary>
/// Serializes admission with SQLite's writer lock so replay works across host processes.
/// </summary>
internal sealed class FindingSqlRepository(IDbContextFactory<FindingsDbContext> factory) : IFindingRepository
{
    /// <inheritdoc/>
    public ValueTask InitializeAsync(CancellationToken cancellationToken) =>
        FindingsDatabaseMigrator.ApplyAsync(factory, cancellationToken);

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
            var row = await AddFindingAsync(db, finding, cancellationToken);
            if (request.PullRequest is { } observation)
                row.PullRequest = await ObservePullRequestAsync(db, row.RepositoryKey, observation, cancellationToken);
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
                throw new McpException("MOD102: Registration outcome is uncertain. Reconcile using the same operation key.", error);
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
            Detail = new(finding.Owner.Value, row.OriginKind, finding.Origin.FlagId?.Value, finding.UpdatedAt,
                Detail(finding.InitialContentRevision), Detail(finding.CurrentContentRevision),
                finding.Notes.Select(note => new NoteDetail(note.Id.Value, note.Body, note.CreatedAt, note.UpdatedAt,
                    note.Placement is { } placement ? CodeLocationPayload.FromDomain(placement) : null)).ToArray(), row.PullRequest?.ToDomain())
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

        await AdmitRevisionAsync(db, updated.CurrentContentRevision, cancellationToken);
        row.CurrentRevisionId = updated.CurrentContentRevisionId.RevisionId.Value;
        row.UpdatedUtcTicks = updated.UpdatedAt.UtcTicks;
        row.UpdatedOffsetMinutes = (short)updated.UpdatedAt.Offset.TotalMinutes;
        row.Version = checked(row.Version + 1);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }, cancellationToken);

    /// <summary>Imports retained evidence and its pull request in the same transaction.</summary>
    internal ValueTask<bool> ImportAsync(string id, FindingRegistration request, ConcernContentRevision original, DateTimeOffset createdAt,
        DateTimeOffset updatedAt, CancellationToken cancellationToken) => ExecuteAsync(async db =>
    {
        var observation = request.PullRequest ?? throw new ArgumentException("A pull request observation is required.", nameof(request));
        var repository = request.Revision.Reference.Scope.RepositoryKey.Value;
        await db.Database.OpenConnectionAsync(cancellationToken);
        using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        using var enlistment = db.Database.UseTransaction(transaction);
        var target = observation.TargetRepository;
        var provider = target.Provider switch { "ado" => "AzureDevOps", "github" => "GitHub", _ => target.Provider };
        var organization = target.Organization.TrimEnd('/');
        var known = await db.Database.SqlQuery<string>($"""
            SELECT DISTINCT r.id AS Value FROM epic_repositories r
            JOIN epic_repository_remotes m ON m.repository_id = r.id
            JOIN epic_provider_connections p ON p.id = m.connection_id
            WHERE r.legacy_key = {repository} AND p.provider = {provider}
                AND rtrim(p.service_url, '/') = {organization} COLLATE NOCASE
                AND json_extract(m.repository_locator, '$.repository') = {target.NativeRepositoryId}
            """).ToListAsync(cancellationToken);
        if (known.Count != 1)
            throw new ArgumentException("The Finding owner and pull request must resolve to one registered repository.", nameof(request));

        var existing = await db.Set<FindingRow>().Include(x => x.InitialRevision).Include(x => x.CurrentRevision)
            .SingleOrDefaultAsync(x => x.FindingId == id, cancellationToken);
        var pullRequest = await ObservePullRequestAsync(db, repository, observation, cancellationToken);
        if (existing is not null)
        {
            if (existing.RepositoryKey != repository || existing.PullRequestReference != pullRequest.Reference ||
                existing.OwnerReference != request.Owner.Value || existing.CreatedUtcTicks != createdAt.UtcTicks)
                throw new ArgumentException("The Finding ID already refers to different imported evidence.", nameof(id));

            var initial = ReadRevision(existing.InitialRevision);
            var current = ReadRevision(existing.CurrentRevision);
            if (!Matches(initial, original) && !Matches(initial, request.Revision))
                throw new ArgumentException("The retained initial evidence differs from the import source.", nameof(id));
            if (!Matches(current, request.Revision))
            {
                if (!Matches(current, original))
                    throw new ArgumentException("The Finding already has a different current revision.", nameof(id));
                await AdmitRevisionAsync(db, request.Revision, cancellationToken);
                existing.CurrentRevisionId = request.Revision.Reference.RevisionId.Value;
                existing.Version = checked(existing.Version + 1);
            }
        }
        else
        {
            var finding = DomainFinding.Rehydrate(new(id), request.Owner, null, request.Revision, request.Revision,
                createdAt, updatedAt, []);
            var row = await AddFindingAsync(db, finding, cancellationToken);
            row.PullRequest = pullRequest;
        }

        await db.SaveChangesAsync(cancellationToken);
        transaction.Commit();
        return existing is null;
    }, cancellationToken);

    private static bool Matches(ConcernContentRevision retained, ConcernContentRevision candidate) =>
        retained.Reference == candidate.Reference && retained.HasSameContent(candidate);

    private static async Task<PullRequestRow> ObservePullRequestAsync(FindingsDbContext db, string repositoryKey,
        PullRequest value, CancellationToken token)
    {
        var target = value.TargetRepository;
        var row = await db.Set<PullRequestRow>().FindAsync([repositoryKey, value.Reference], token);
        if (row is null)
        {
            row = new PullRequestRow
            {
                RepositoryKey = repositoryKey, Reference = value.Reference,
                Provider = target.Provider, Organization = target.Organization, NativeRepositoryId = target.NativeRepositoryId
            };
            db.Add(row);
        }
        else if (row.Provider != target.Provider || row.Organization != target.Organization ||
            row.NativeRepositoryId != target.NativeRepositoryId)
        {
            throw new ArgumentException("The pull request does not match the retained repository identity.");
        }

        if (db.Entry(row).State == EntityState.Added || value.ObservedAtUtc > row.ObservedAtUtc)
            row.Observe(value);
        else if (value.ObservedAtUtc == row.ObservedAtUtc && row.SourceRepository is null &&
            value.SourceRepository is not null && row.SourceRefName == value.SourceRefName)
            row.SourceRepository = value.SourceRepository;
        return row;
    }

    private static IQueryable<FindingRow> WithDetails(FindingsDbContext db) => db.Set<FindingRow>()
        .Include(x => x.Receipt).Include(x => x.InitialRevision).Include(x => x.CurrentRevision).Include(x => x.Notes).Include(x => x.PullRequest);

    /// <summary>
    /// Stages the complete Finding state for the caller's unit of work.
    /// </summary>
    internal static async Task<FindingRow> AddFindingAsync(FindingsDbContext db, DomainFinding finding, CancellationToken token)
    {
        var initial = finding.InitialContentRevision;
        var current = finding.CurrentContentRevision;
        await AdmitRevisionAsync(db, initial, token);
        if (current.Reference != initial.Reference)
            await AdmitRevisionAsync(db, current, token);

        var flagId = finding.Origin.FlagId?.Value;
        var row = new FindingRow
        {
            FindingId = finding.Id.Value,
            OwnerReference = finding.Owner.Value,
            OriginKind = flagId is null ? "direct" : "accepted_flag",
            SourceFlagId = flagId,
            RepositoryKey = initial.Reference.Scope.RepositoryKey.Value,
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
                    ? JsonSerializer.Serialize(CodeLocationPayload.FromDomain(placement), ModuleContract.Json) : null
            });
        }

        db.Add(row);
        return row;
    }

    private static async Task AdmitRevisionAsync(FindingsDbContext db, ConcernContentRevision revision, CancellationToken token)
    {
        var reference = revision.Reference;
        var existing = await db.Set<RevisionRow>().FindAsync([reference.Scope.RepositoryKey.Value, reference.RevisionId.Value], token);
        if (existing is not null)
        {
            if (!ReadRevision(existing).HasSameContent(revision))
                throw new ArgumentException("Revision identity already belongs to different evidence.");
            return;
        }

        db.Add(new RevisionRow
        {
            RepositoryKey = reference.Scope.RepositoryKey.Value,
            RevisionId = reference.RevisionId.Value,
            EvidenceSchemaVersion = revision.SchemaVersion,
            Title = revision.Content.Title,
            ShortDescription = revision.Content.ShortDescription,
            Severity = revision.Content.Severity.Value,
            EvidencePayloadJson = JsonSerializer.SerializeToUtf8Bytes(new StoredEvidence(1, EvidencePayloadV1.FromContent(revision.Content)), ModuleContract.Json),
            ReportBytes = revision.GetReportBytes(),
            BlockMetadata = revision.BlockMetadata,
            DigestSha256 = revision.Digest
        });
    }

    /// <summary>Reads the persisted evidence envelope without loading the report.</summary>
    internal static EvidencePayloadV1 ReadEvidence(byte[] payload) =>
        JsonSerializer.Deserialize<StoredEvidence>(payload, ModuleContract.Json) is { Version: 1, Payload: not null } evidence
            ? evidence.Payload
            : throw new InvalidDataException("Missing or unsupported evidence payload.");

    private static ConcernContentRevision ReadRevision(RevisionRow row)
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
        row.OriginKind switch
        {
            "direct" when row.SourceFlagId is null => null,
            "accepted_flag" when row.SourceFlagId is not null => new(row.SourceFlagId),
            _ => throw new InvalidDataException("Invalid Finding origin.")
        },
        ReadRevision(row.InitialRevision), ReadRevision(row.CurrentRevision), At(row.CreatedUtcTicks, row.CreatedOffsetMinutes),
        At(row.UpdatedUtcTicks, row.UpdatedOffsetMinutes),
        row.Notes.OrderBy(x => x.Ordinal).Select(ReadNote).ToArray());

    private static Note ReadNote(NoteRow row)
    {
        var placement = row.PlacementJson is null ? null :
            (JsonSerializer.Deserialize<CodeLocationPayload>(row.PlacementJson, ModuleContract.Json)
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

    private async ValueTask<T> ExecuteAsync<T>(Func<FindingsDbContext, Task<T>> action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            await using var db = await factory.CreateDbContextAsync(token);
            return await action(db);
        }
        catch (DbUpdateConcurrencyException error)
        {
            throw new McpException("Findings update conflicts with a newer version.", error);
        }
        catch (Exception error) when (error is SqliteException or DbUpdateException or IOException or InvalidDataException or JsonException)
        {
            throw new McpException("MOD101: Findings storage is unavailable or contains invalid data.", error);
        }
    }
}
