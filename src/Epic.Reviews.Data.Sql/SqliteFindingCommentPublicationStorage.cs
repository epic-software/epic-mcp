using System.Security.Cryptography;
using System.Text.Json;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Commits dispatch ownership before network access so a restart cannot replay an unacknowledged provider write.
/// </summary>
public sealed class SqliteFindingCommentPublicationStorage(IDbContextFactory<ReviewsDbContext> factory) : IFindingCommentPublicationStorage
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    /// <inheritdoc />
    public async Task<FindingCommentClaim> ClaimAsync(PostFindingComment command, PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        await using ReviewsDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        await db.Database.OpenConnectionAsync(cancellationToken);
        using SqliteTransaction transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        using IDbContextTransaction? enlistment = db.Database.UseTransaction(transaction);
        string key = command.OperationKey.ToString("D");
        byte[] fingerprint = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Command = command, Target = identity }, s_json));
        FindingCommentPublication? row = await db.Set<FindingCommentPublication>().SingleOrDefaultAsync(item => item.OperationKey == key, cancellationToken);
        if (row is not null)
        {
            if (!row.RequestFingerprint.AsSpan().SequenceEqual(fingerprint))
            {
                throw new ArgumentException("The comment operation key already belongs to different content or placement.", nameof(command));
            }
            FindingCommentReceipt retained = Read(row);
            if (retained.Status != FindingCommentStatus.Rejected)
            {
                return new(false, retained);
            }
        }
        var receipt = new FindingCommentReceipt(command.OperationKey, command.FindingId, command.RevisionId,
            command.Body, command.Placement, FindingCommentStatus.Uncertain, null,
            "Posting may still be in progress or may have completed. Check the pull request before posting another comment.", null);
        if (row is null)
        {
            row = new() { OperationKey = key, FindingId = new(command.FindingId), RequestFingerprint = fingerprint };
            db.Add(row);
        }
        Write(row, receipt);
        await db.SaveChangesAsync(cancellationToken);
        transaction.Commit();
        return new(true, receipt);
    }

    /// <inheritdoc />
    public async Task<FindingCommentReceipt> CompleteAsync(FindingCommentReceipt receipt, CancellationToken cancellationToken)
    {
        await using ReviewsDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        string key = receipt.OperationKey.ToString("D");
        FindingCommentPublication row = await db.Set<FindingCommentPublication>().SingleAsync(item => item.OperationKey == key, cancellationToken);
        if (row.Status == FindingCommentStatus.Posted)
        {
            return Read(row);
        }
        Write(row, receipt);
        await db.SaveChangesAsync(cancellationToken);
        return receipt;
    }

    internal static FindingCommentReceipt Read(FindingCommentPublication row) =>
        JsonSerializer.Deserialize<FindingCommentReceipt>(row.ReceiptJson, s_json) ?? throw new InvalidDataException("The comment publication receipt is invalid.");

    private static void Write(FindingCommentPublication row, FindingCommentReceipt receipt)
    {
        row.Status = receipt.Status;
        row.ReceiptJson = JsonSerializer.Serialize(receipt, s_json);
    }
}

/// <summary>
/// Retains operational publication state without turning provider threads into Finding-owned notes.
/// </summary>
internal sealed class FindingCommentPublication
{
    public string OperationKey { get; set; } = null!;
    public FindingId FindingId { get; set; } = null!;
    public byte[] RequestFingerprint { get; set; } = null!;
    public FindingCommentStatus Status { get; set; }
    public string ReceiptJson { get; set; } = null!;
}

/// <summary>
/// Keeps publication retry identity unique and prevents orphaned Finding receipts.
/// </summary>
internal sealed class FindingCommentPublicationConfiguration : IEntityTypeConfiguration<FindingCommentPublication>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<FindingCommentPublication> builder)
    {
        builder.ToTable("FindingCommentPublications", table =>
        {
            table.HasCheckConstraint("CK_FindingCommentPublications_Fingerprint", "length(RequestFingerprint) = 32");
            table.HasCheckConstraint("CK_FindingCommentPublications_Status", "Status IN ('Uncertain', 'Rejected', 'Posted')");
        });
        builder.HasKey(item => item.OperationKey);
        builder.Property(item => item.FindingId).HasConversion(value => value.Value, value => new FindingId(value));
        builder.Property(item => item.Status).HasConversion<string>();
        builder.HasOne<Domain.Finding>().WithMany().HasForeignKey(item => item.FindingId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(item => new { item.FindingId, item.Status });
    }
}
