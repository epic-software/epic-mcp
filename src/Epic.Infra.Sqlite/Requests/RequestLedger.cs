using System.Text.Json;
using Epic.Requests;
using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sqlite;

/// <summary>
/// Keeps the record of requests: one table for all modules, with a row for every typed request that committed.
/// </summary>
/// <remarks>
/// <para>
/// A store operation calls <see cref="Find"/> as the first step inside its write and <see cref="Add"/> as the last
/// one before the commit, on the context of that write. The lookup and the row then see and join the same
/// transaction as the effect of the request, so the handler of a request type writes no repeat rule of its own.
/// Between the two the operation compares its precondition and draws the budget of the effect.
/// </para>
/// <para>
/// Each module keeps a model of its own, so a module that runs typed requests adds the table to that model with
/// <see cref="Configure"/>, and the deployment model adds it once. The table belongs to no module.
/// </para>
/// </remarks>
public static class RequestLedger
{
    /// <summary>
    /// The name of the table.
    /// </summary>
    public const string Table = "Requests";

    /// <summary>
    /// Adds the table of requests to a model.
    /// </summary>
    /// <param name="model">The model of a module that runs typed requests, or the deployment model.</param>
    public static void Configure(ModelBuilder model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Entity<RequestRow>(row =>
        {
            row.ToTable(Table, table => table.HasCheckConstraint("CK_Requests_ReceiptJson", "json_valid(ReceiptJson)"));
            row.HasKey(value => value.RequestId);
            row.Property(value => value.RequestId).ValueGeneratedNever();
            row.HasIndex(value => new { value.WorkspaceId, value.CommittedAt });
        });
    }

    /// <summary>
    /// Looks a request up by its ID, as the first step inside a write.
    /// </summary>
    /// <param name="db">The context of the write, inside its transaction.</param>
    /// <param name="request">The request that arrived.</param>
    /// <returns>
    /// That the ID was not used, that the same request committed earlier, with what it made, or that the ID was used
    /// for another request.
    /// </returns>
    /// <exception cref="JsonException">
    /// The kept receipt of the earlier request cannot be read: it is not a receipt, or it holds text that is not valid
    /// Unicode. The check constraint of the table lets both pass, because both can be valid JSON.
    /// </exception>
    public static RequestLookup Find(DbContext db, RequestEntry request)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(request);
        RequestRow? kept = db.Set<RequestRow>().AsNoTracking().SingleOrDefault(row => row.RequestId == request.RequestId);
        if (kept is null)
        {
            return new RequestLookup.Unused();
        }

        // The fingerprint covers the type, the version, the target and the content, so one comparison tells a repeat.
        return string.Equals(kept.Fingerprint, request.Fingerprint, StringComparison.Ordinal)
            ? new RequestLookup.Repeat(RequestMade.Read(kept.ReceiptJson))
            : new RequestLookup.Reused();
    }

    /// <summary>
    /// Adds the row of a request to a write, as the last step before its commit.
    /// </summary>
    /// <param name="db">The context of the write, inside its transaction.</param>
    /// <param name="request">The request that the write applies.</param>
    /// <param name="workspaceId">The workspace of the target, or <see langword="null"/> for a target outside any workspace.</param>
    /// <param name="made">What the request made, which a repeat gets back.</param>
    /// <param name="committedAt">The time of the commit.</param>
    public static void Add(DbContext db, RequestEntry request, Guid? workspaceId, RequestMade made, DateTimeOffset committedAt)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(made);
        db.Set<RequestRow>().Add(new()
        {
            RequestId = request.RequestId,
            Type = request.Type,
            Version = request.Version,
            Fingerprint = request.Fingerprint,
            Target = request.Target,
            WorkspaceId = workspaceId,
            Outcome = RequestOutcome.Applied.Name(),
            ReceiptJson = made.ToJson(),
            Door = request.Origin.Door.Name(),
            Asker = request.Origin.Asker,
            Confirmed = request.Confirmed,
            CommittedAt = committedAt
        });
    }
}
