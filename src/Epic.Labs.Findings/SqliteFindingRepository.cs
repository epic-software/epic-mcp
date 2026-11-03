using System.Security.Cryptography;
using System.Text.Json;
using Epic.Domain.Reviews;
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
internal sealed class SqliteFindingRepository(IDbContextFactory<FindingsDbContext> factory) : IFindingRepository
{
    /// <inheritdoc/>
    public async ValueTask InitializeAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var path = db.Database.GetDbConnection().DataSource;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await db.Database.OpenConnectionAsync(cancellationToken);
        await using (var command = db.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText = "SELECT 1 FROM pragma_table_info('findings') WHERE name = 'operation_key'";
            if (await command.ExecuteScalarAsync(cancellationToken) is not null)
                throw new LegacyFindingsDatabaseException();
        }

        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);

        if (string.Equals(Environment.GetEnvironmentVariable("MCP_FINDINGS_SEED_DEMO"), "true", StringComparison.OrdinalIgnoreCase))
        {
            var demo = new RegisterFinding("demo-finding-registration-v1", "Demo Finding", "Example of retained evidence.",
                "demo-owner", "demo-repository", "demo-revision-001", 1, "demo", "");
            await RegisterAsync(demo.Validate(), "demo-finding-001", DateTimeOffset.UnixEpoch, cancellationToken);
        }
    }

    /// <inheritdoc/>
    public ValueTask<Finding> RegisterAsync(FindingRegistration request, CancellationToken cancellationToken) =>
        RegisterAsync(request, Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow, cancellationToken);

    private ValueTask<Finding> RegisterAsync(FindingRegistration request, string id, DateTimeOffset now, CancellationToken cancellationToken) =>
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
                revision.Digest
            }));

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
                if (id == "demo-finding-001" && (receipt.FindingId != id || receipt.CommittedUtcTicks != now.UtcTicks))
                    throw new InvalidOperationException("Demo registration conflicts with an existing Finding.");
                return Summary(receipt.Finding, key, receipt.Finding.InitialRevision);
            }

            var finding = DomainFinding.CreateDirect(new(id), request.Owner, revision, now);
            var row = await AddFindingAsync(db, finding, cancellationToken);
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
        if (row is null) return null;
        var finding = Rehydrate(row);
        return Summary(row, row.Receipt?.OperationKey, row.CurrentRevision) with
        {
            Detail = new(finding.Owner.Value, row.OriginKind, finding.Origin.FlagId?.Value, finding.UpdatedAt,
                Detail(finding.InitialContentRevision), Detail(finding.CurrentContentRevision),
                finding.RemarkIds.Select(x => x.Value).ToArray())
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

    private static IQueryable<FindingRow> WithDetails(FindingsDbContext db) => db.Set<FindingRow>()
        .Include(x => x.Receipt).Include(x => x.InitialRevision).Include(x => x.CurrentRevision).Include(x => x.RemarkLinks);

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
        for (var ordinal = 0; ordinal < finding.RemarkIds.Count; ordinal++)
        {
            row.RemarkLinks.Add(new RemarkLinkRow
            {
                FindingId = row.FindingId,
                Ordinal = ordinal,
                RemarkId = finding.RemarkIds[ordinal].Value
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

    private static ConcernContentRevision ReadRevision(RevisionRow row)
    {
        var evidence = JsonSerializer.Deserialize<StoredEvidence>(row.EvidencePayloadJson, ModuleContract.Json);
        if (evidence is not { Version: 1, Payload: not null })
            throw new InvalidDataException("Missing or unsupported evidence payload.");
        ConcernContentRevision revision;
        try
        {
            revision = new(new(new(new(row.RepositoryKey)), new(row.RevisionId)), row.EvidenceSchemaVersion,
                evidence.Payload.ToContent(row.Title, row.ShortDescription, row.Severity), row.ReportBytes, row.BlockMetadata);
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
        row.RemarkLinks.OrderBy(x => x.Ordinal).Select(x => new RemarkId(x.RemarkId)).ToArray());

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

/// <summary>
/// Provides a path-free recovery diagnostic for the original schema.
/// </summary>
internal sealed class LegacyFindingsDatabaseException() : InvalidOperationException(
    "Legacy Findings database requires explicit migration or a new database. Set MCP_FINDINGS_DATABASE to a new path.");
