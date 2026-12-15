using Epic.Index;
using Epic.Mcp;
using Epic.Mcp.Launch;
using Microsoft.Extensions.Logging;

namespace Epic.Modules.Index.Launch;

/// <summary>
/// Opens the view surface of the host to the Index view of a connected installation.
/// </summary>
/// <remarks>
/// <para>
/// The origin is the origin of the host for a page, as a browser writes it, which the resource of the app declares as
/// the one address the page may connect to. A host that has none, such as one given as an IP address, gives no
/// access and is asked nothing. The ticket comes from the host, as the signed-in person, within one operation of the
/// host like every other request of a call.
/// </para>
/// <para>
/// A ticket lets the page read Index data, so the caller must be allowed to read Index here first: the access is
/// authorized as a read tool is, permission and permit of the budget alike, before anything is asked of the host,
/// the contract included. A caller who may not read, or whose budget is spent, gets no access and the host is sent
/// nothing.
/// </para>
/// <para>
/// Every classified failure of the request leaves the launch without access: only the cancellation of the caller
/// ends it. Only the kind of a failure is logged, never its message and never a ticket.
/// </para>
/// </remarks>
/// <param name="host">The host of the installation.</param>
/// <param name="access">
/// Asks the host for a ticket, or <see langword="null"/> when the provider of the host registered none: the view then
/// reads through the tools only.
/// </param>
/// <param name="authorization">Decides whether the caller may read Index, as it does for the tools.</param>
/// <param name="logger">Records why there is no access.</param>
internal sealed partial class IndexHostView(IIndexHostProvider host, IIndexViewAccess? access, ICapabilityAuthorization authorization,
    ILogger<IndexHostView> logger) : IAppHostView
{
    /// <inheritdoc/>
    public string View => IndexModule.ModuleId;

    /// <inheritdoc/>
    public async ValueTask<AppHostAccess?> OpenAsync(CancellationToken cancellationToken)
    {
        if (access is null || host.PageOrigin is not { } origin || !MayRead())
        {
            return null;
        }

        using IDisposable operation = host.BeginOperation();
        try
        {
            return await access.IssueAsync(cancellationToken) is { } ticket ? new(origin, ticket.Ticket, ticket.ExpiresAt) : null;
        }
        catch (Exception failure) when (failure is not OperationCanceledException && IndexFailures.Classify(failure) is { } known)
        {
            NoTicket(logger, known.Failure.ToString());
            return null;
        }
    }

    // The demand of a read tool: the permission, and a permit when the installation counts reads.
    private bool MayRead()
    {
        try
        {
            authorization.Demand(IndexActions.Read);
            return true;
        }
        catch (Exception refusal) when (refusal is CapabilityDeniedException or IBudgetRefusal)
        {
            return false;
        }
    }

    [LoggerMessage(EventId = 3110, Level = LogLevel.Warning, Message = "The host gave no view ticket ({Failure}). The Index view opens without it.")]
    private static partial void NoTicket(ILogger logger, string failure);
}
