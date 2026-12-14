using System.Text.Json;
using Epic.Index;
using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql.Publishing;

/// <summary>
/// Keeps the receipt of a publish under its plan, in one table of the shared SQLite file.
/// </summary>
/// <remarks>
/// <para>
/// The plan is the key, as its text with the host it went to. A plan is computed from the address of an index and from
/// what would be sent, so the key names one publish, and the table needs no column for the index or the host.
/// </para>
/// <para>
/// The table is not narrowed by the operator's workspace limit: a plan is looked up by its exact text, and the
/// caller that reads the address out of a plan decides whether the index may be reached.
/// </para>
/// </remarks>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="clock">Gives the time a receipt is kept.</param>
internal sealed class SqliteIndexPublishReceipts(IDbContextFactory<IndexDbContext> factory, TimeProvider clock) : IIndexPublishReceipts
{
    private const string ReceiptEnvelope = "epic-index-publish-receipt-v1";
    private readonly SqliteUnitOfWork<IndexDbContext> _work = new(factory, QueryTrackingBehavior.NoTracking);

    /// <inheritdoc/>
    /// <exception cref="IndexStorageException">The Index database cannot be read.</exception>
    public async Task<IndexPublishReceipt?> FindAsync(string plan, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(plan);
        string? kept = await _work.ReadAsync(db => db.IndexPublishReceipts.Where(row => row.Plan == plan).Select(row => row.ReceiptJson)
            .SingleOrDefaultAsync(cancellationToken), IndexStorageFailures.Translate, cancellationToken);
        return kept is null ? null : new(ReceiptText(kept), kept);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The lookup and the write share the writer lock, so two callers that keep a receipt under the same plan at
    /// the same moment keep one: the second waits for the lock, finds the first and returns it.
    /// </remarks>
    /// <exception cref="IndexStorageException">The Index database cannot be read or updated.</exception>
    /// <exception cref="IndexCommitUnknownException">The commit could not be confirmed. Keeping the receipt again is safe.</exception>
    public Task<string> KeepAsync(string plan, string receipt, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(plan);
        ArgumentNullException.ThrowIfNull(receipt);
        return CompleteAsync(() => _work.Write<string>(db =>
        {
            if (db.IndexPublishReceipts.Where(row => row.Plan == plan).Select(row => row.ReceiptJson).SingleOrDefault() is { } kept)
            {
                return new(ReceiptText(kept), HasWrite: false);
            }

            // The same reply can be kept after a rerun. Its new revision cannot compare equal to that of a prior run.
            string keptWithRevision = JsonSerializer.Serialize(new[] { ReceiptEnvelope, Guid.NewGuid().ToString("N"), receipt });
            db.IndexPublishReceipts.Add(new() { Plan = plan, ReceiptJson = keptWithRevision, KeptAtUtc = clock.GetUtcNow() });
            return new(receipt, HasWrite: true);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            "The Index commit could not be confirmed. Keep the receipt of the publish again under the same plan."), cancellationToken));
    }

    /// <inheritdoc/>
    /// <exception cref="IndexStorageException">The Index database cannot be read or updated.</exception>
    /// <exception cref="IndexCommitUnknownException">The commit could not be confirmed. Removing the receipt again is safe.</exception>
    public Task ForgetAsync(string plan, string revision, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(plan);
        ArgumentException.ThrowIfNullOrEmpty(revision);
        return CompleteAsync(() => _work.Write<bool>(db =>
        {
            if (db.IndexPublishReceipts.SingleOrDefault(row => row.Plan == plan && row.ReceiptJson == revision) is not { } kept)
            {
                return new(false, HasWrite: false);
            }

            db.IndexPublishReceipts.Remove(kept);
            return new(true, HasWrite: true);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            "The Index commit could not be confirmed. Publish the same plan again."), cancellationToken));
    }

    // Older rows contain a bare receipt. Return it as-is, so a damaged receipt is still classified by the caller.
    private static string ReceiptText(string kept)
    {
        if (!kept.StartsWith('[', StringComparison.Ordinal))
        {
            return kept;
        }

        try
        {
            using var json = JsonDocument.Parse(kept);
            JsonElement root = json.RootElement;
            return root.GetArrayLength() == 3 && root[0].ValueKind == JsonValueKind.String && root[0].GetString() == ReceiptEnvelope
                && root[1].ValueKind == JsonValueKind.String && Guid.TryParseExact(root[1].GetString(), "N", out _)
                && root[2].ValueKind == JsonValueKind.String ? root[2].GetString()! : kept;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
        {
            // Escaped invalid text can parse successfully and fail only when GetString decodes it.
            return kept;
        }
    }

    // SQLite writes run where they are called. The result, a failure or a cancellation reaches the caller through the task.
    private static Task<T> CompleteAsync<T>(Func<T> write)
    {
        try
        {
            return Task.FromResult(write());
        }
        catch (OperationCanceledException canceled)
        {
            return Task.FromCanceled<T>(canceled.CancellationToken.IsCancellationRequested ? canceled.CancellationToken : new(canceled: true));
        }
#pragma warning disable CA1031 // The failure is not handled here: it is handed to the caller through the task.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            return Task.FromException<T>(failure);
        }
    }
}
