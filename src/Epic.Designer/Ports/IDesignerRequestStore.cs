using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer;

/// <summary>
/// Runs one operation of a Designer service as a recorded request: what the operation writes and the record of the
/// request are committed together, and a repeat of an applied request is answered from its record.
/// </summary>
public interface IDesignerRequestStore
{
    /// <summary>
    /// Runs <paramref name="operation"/> as the request <paramref name="request"/> and commits it with its record.
    /// </summary>
    /// <remarks>
    /// <list type="number">
    /// <item><description>The storage opens one write unit for <paramref name="workspaceId"/>.</description></item>
    /// <item><description>
    /// It looks the request ID up in the record of requests. A repeat, with the same fingerprint, returns
    /// <see cref="DesignerRequestWrite{T}.Committed"/> with the kept effects, <c>Repeated</c> true and no value, and
    /// <paramref name="operation"/> does not run. An ID that a request with another fingerprint used returns
    /// <see cref="DesignerRequestWrite{T}.Reused"/>.
    /// </description></item>
    /// <item><description>
    /// Otherwise it runs <paramref name="operation"/>. Every read and write of a Designer store that the operation
    /// makes in its asynchronous flow joins the open unit: it uses the same transaction, opens none of its own and
    /// commits nothing. A joined write saves its changes inside the open transaction when it returns, so a later
    /// read in the same operation sees them.
    /// </description></item>
    /// <item><description>
    /// When the operation returned, the storage calls <paramref name="made"/> with its value, draws
    /// <paramref name="budget"/>, adds the row of the request and commits once.
    /// </description></item>
    /// <item><description>
    /// An operation that wrote nothing is recorded as well: the request was applied, and its effects may be empty.
    /// </description></item>
    /// </list>
    /// <para>
    /// When <paramref name="operation"/> or <paramref name="made"/> fails, nothing is committed and the failure
    /// reaches the caller as the Designer stores report failures: a conflict as <see cref="DesignerConflictException"/>,
    /// a storage failure as <see cref="DesignerStorageException"/>, and the refusals of the services unchanged.
    /// </para>
    /// </remarks>
    /// <typeparam name="T">The type of what the operation returns.</typeparam>
    /// <param name="request">What the record keeps of the request.</param>
    /// <param name="budget">The budget of the effect, drawn once the request is known to be new.</param>
    /// <param name="workspaceId">The workspace the request writes in.</param>
    /// <param name="operation">Calls one operation of a Designer service.</param>
    /// <param name="made">Names what the request made from what the operation returned.</param>
    /// <param name="cancellationToken">Ends the request before its commit.</param>
    /// <returns>What became of the request.</returns>
    Task<DesignerRequestWrite<T>> RunAsync<T>(RequestEntry request, RequestBudget budget, Guid workspaceId,
        Func<CancellationToken, Task<T>> operation, Func<T, RequestMade> made, CancellationToken cancellationToken);
}
