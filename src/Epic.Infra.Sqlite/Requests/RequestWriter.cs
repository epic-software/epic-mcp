using System.Text.Json;
using Epic.Requests;
using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sqlite;

/// <summary>
/// Runs the write of a typed request: the one place that knows in which order its steps go.
/// </summary>
/// <remarks>
/// <para>
/// All steps run in one transaction, under the writer lock, in this order:
/// </para>
/// <list type="number">
/// <item>The limit of the operator: whether this installation serves the workspace.</item>
/// <item>The look for an earlier request with this ID, in the record of requests and in the tables of the module.</item>
/// <item>The rules of the module on what is retained, and the effect that it stages.</item>
/// <item>The budget of the effect.</item>
/// <item>The row of the request, and the commit.</item>
/// </list>
/// <para>
/// So the look sees the state that the commit changes, and two identical requests at the same moment commit once: the
/// second waits for the lock and then finds the row. A repeat and a refused request draw no budget. A budget that is
/// spent drops what was staged. A workspace that is not served is refused before anything tells whether the ID was used.
/// </para>
/// <para>
/// Safe for concurrent use. Each write has a context of its own.
/// </para>
/// </remarks>
/// <typeparam name="TContext">The context of the module. Its model holds the table of requests.</typeparam>
/// <param name="work">Runs each write of the module.</param>
/// <param name="clock">Gives the time of a commit.</param>
public sealed class RequestWriter<TContext>(SqliteUnitOfWork<TContext> work, TimeProvider clock) where TContext : DbContext
{
    /// <summary>
    /// Commits the effect of one request with its row, or finds out why not.
    /// </summary>
    /// <typeparam name="TRefusal">The reasons of the module to refuse a request.</typeparam>
    /// <param name="request">The request, as the record keeps it.</param>
    /// <param name="budget">The budget of the effect.</param>
    /// <param name="workspace">
    /// Gives the workspace of the target when this installation serves it, and throws otherwise. Gives
    /// <see langword="null"/> for a target outside any workspace.
    /// </param>
    /// <param name="trace">Tells what the tables of the module know about the request ID. It changes nothing.</param>
    /// <param name="stage">Applies the rules of the module and stages the effect in the context. It saves nothing.</param>
    /// <param name="translate">Turns a failure of the storage into one of the module, or gives <see langword="null"/> to let it through.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>How the write ended.</returns>
    public RequestWrite<TRefusal> Write<TRefusal>(RequestEntry request, RequestBudget budget, Func<Guid?> workspace,
        Func<TContext, RequestTrace> trace, Func<TContext, RequestStaging<TRefusal>> stage,
        Func<Exception, SqliteOperationPhase, Exception?> translate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(trace);
        ArgumentNullException.ThrowIfNull(stage);
        return work.Write<RequestWrite<TRefusal>>(db =>
        {
            Guid? served = workspace();
            if (Earlier<TRefusal>(db, request, trace(db)) is { } settled)
            {
                return new(settled, HasWrite: false);
            }

            return Finish(db, request, budget, served, stage(db));
        }, translate, cancellationToken);
    }

    /// <summary>
    /// Commits the effect of one request with its row, or finds out why not, for a module whose rules are awaited.
    /// </summary>
    /// <remarks>
    /// The steps and their order are those of <see cref="Write{TRefusal}"/>. Only the rules and the staging are awaited.
    /// </remarks>
    /// <typeparam name="TRefusal">The reasons of the module to refuse a request.</typeparam>
    /// <param name="request">The request, as the record keeps it.</param>
    /// <param name="budget">The budget of the effect.</param>
    /// <param name="workspace">
    /// Gives the workspace of the target when this installation serves it, and throws otherwise. Gives
    /// <see langword="null"/> for a target outside any workspace.
    /// </param>
    /// <param name="trace">
    /// Tells what the tables of the module know about the request ID, or is <see langword="null"/> for a module whose
    /// tables keep no trace of it. Only the record of requests then tells whether the ID was used, and a repeat is
    /// answered with the receipt that is kept there, as it is.
    /// </param>
    /// <param name="stage">
    /// Applies the rules of the module and stages the effect in the context. It may save inside the transaction of the
    /// write, and it commits nothing.
    /// </param>
    /// <param name="translate">Turns a failure of the storage into one of the module, or gives <see langword="null"/> to let it through.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>How the write ended.</returns>
    public Task<RequestWrite<TRefusal>> WriteAsync<TRefusal>(RequestEntry request, RequestBudget budget, Func<Guid?> workspace,
        Func<TContext, RequestTrace>? trace, Func<TContext, Task<RequestStaging<TRefusal>>> stage,
        Func<Exception, SqliteOperationPhase, Exception?> translate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(stage);
        return work.WriteAsync<RequestWrite<TRefusal>>(async db =>
        {
            Guid? served = workspace();
            if (Earlier<TRefusal>(db, request, trace?.Invoke(db)) is { } settled)
            {
                return new(settled, HasWrite: false);
            }

            return Finish(db, request, budget, served, await stage(db).ConfigureAwait(false));
        }, translate, cancellationToken);
    }

    // The budget goes after the rules, so a refused request does not pay, and before the row, which is the last step.
    private SqliteWrite<RequestWrite<TRefusal>> Finish<TRefusal>(TContext db, RequestEntry request, RequestBudget budget, Guid? served,
        RequestStaging<TRefusal> staging) => staging switch
        {
            RequestStaging<TRefusal>.Refused refused => new(new RequestWrite<TRefusal>.Refused(refused.Reason), HasWrite: false),
            RequestStaging<TRefusal>.Staged staged => new(Commit<TRefusal>(db, request, budget, served, staged.Made), HasWrite: true)
        };

    private RequestWrite<TRefusal>.Committed Commit<TRefusal>(TContext db, RequestEntry request, RequestBudget budget, Guid? served,
        RequestMade made)
    {
        budget.Draw();
        RequestLedger.Add(db, request, served, made, clock.GetUtcNow());
        return new(made, Repeated: false);
    }

    // What an earlier use of the ID settles about this request, or null for a request that is new. A trace that is null
    // belongs to a module whose tables keep nothing of the ID, so the kept receipt is answered as it is.
    private static RequestWrite<TRefusal>? Earlier<TRefusal>(TContext db, RequestEntry request, RequestTrace? trace)
    {
        RequestLookup found;
        try
        {
            found = RequestLedger.Find(db, request);
        }
        catch (JsonException unreadable)
        {
            // The record reads a receipt only for the same request, so this one belongs to a request that is committed.
            return new RequestWrite<TRefusal>.Damaged(unreadable);
        }

        return found switch
        {
            RequestLookup.Repeat repeat => trace is null || Names(repeat.Made, trace.Made)
                ? new RequestWrite<TRefusal>.Committed(repeat.Made, Repeated: true)
                : new RequestWrite<TRefusal>.Damaged(null),
            RequestLookup.Reused => new RequestWrite<TRefusal>.Reused(),
            RequestLookup.Unused => trace is { IsTaken: true } ? new RequestWrite<TRefusal>.Reused() : null
        };
    }

    private static bool Names(RequestMade kept, IReadOnlyList<RequestEffect>? made)
    {
        if (made is null || kept.Effects.Count != made.Count)
        {
            return false;
        }

        for (int i = 0; i < made.Count; i++)
        {
            if (kept.Effects[i].Kind != made[i].Kind || kept.Effects[i].Address != made[i].Address)
            {
                return false;
            }
        }

        return true;
    }
}
