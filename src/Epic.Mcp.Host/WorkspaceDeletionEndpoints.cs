using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts;

namespace Epic.Mcp.Host;

/// <summary>
/// Admits workspace deletion only on the authenticated loopback listener.
/// </summary>
internal static partial class WorkspaceDeletionEndpoints
{
    /// <summary>
    /// Maps the management catalog, read-only preview and confirmed action when Workspace is present.
    /// </summary>
    internal static void Map(WebApplication app)
    {
        if (app.Services.GetService<DeleteWorkspace>() is not { } deletion
            || app.Services.GetService<IWorkspaceCatalogQueryService>() is not { } catalog)
        {
            return;
        }

        ILogger log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Epic.Workspace.Deletion");
        RouteGroupBuilder routes = app.MapGroup("/api/workspaces");
        routes.MapGet("", (ICapabilityAuthorization authorization, CancellationToken cancellationToken) =>
            RunAsync(authorization, log, WorkspaceActions.Read, () =>
            {
                bool canDelete = authorization.Allows(WorkspaceActions.Write);
                return Task.FromResult(Results.Json(new
                {
                    workspaces = catalog.ListWorkspaces(WorkspaceCatalogScope.OrganizationId, cancellationToken),
                    canDelete,
                    pending = canDelete ? deletion.Pending(authorization.Allows(WorkspaceActions.Checkout)) : []
                }, ModuleContract.Json));
            }));
        routes.MapPost("/{workspaceId:guid}/deletion/preview", (Guid workspaceId, ICapabilityAuthorization authorization, CancellationToken cancellationToken) =>
            RunAsync(authorization, log, WorkspaceActions.Write, async () =>
            {
                authorization.Demand(WorkspaceActions.Read);
                WorkspaceDeletionPreview preview = await deletion.PreviewAsync(workspaceId,
                    authorization.Allows(WorkspaceActions.Checkout), cancellationToken);
                return Results.Json(preview, ModuleContract.Json);
            }));
        routes.MapPost("/{workspaceId:guid}/deletion", (Guid workspaceId, DeletionInput input, ICapabilityAuthorization authorization,
            CancellationToken cancellationToken) => RunAsync(authorization, log, WorkspaceActions.Write, async () =>
            {
                bool retry = input.OperationId is not null;
                if (input.Receipt.HasValue == retry || (input.Receipt ?? input.OperationId) is not { } operationId || operationId == Guid.Empty)
                {
                    return Failure(400, "Supply the confirmed receipt or the retained operation ID.");
                }

                WorkspaceDeletionStatus outcome = await deletion.DeleteAsync(workspaceId, operationId, retry,
                    authorization.Allows(WorkspaceActions.Checkout), cancellationToken);
                return Results.Json(outcome, ModuleContract.Json, statusCode: outcome.CleanupPending ? 202 : 200);
            }));
    }

    private static async Task<IResult> RunAsync(ICapabilityAuthorization authorization, ILogger log, string action, Func<Task<IResult>> invoke)
    {
        try
        {
            authorization.Demand(action);
            return await invoke();
        }
        catch (CapabilityDeniedException)
        {
            return Failure(403, "Workspace management is not authorized.");
        }
        catch (OperationBudgetExceededException)
        {
            return Failure(429, "Wait before trying workspace management again.");
        }
        catch (WorkspaceDeletionException error)
        {
            return Failure(error.Failure switch
            {
                WorkspaceDeletionFailure.Unavailable => 404,
                WorkspaceDeletionFailure.CheckoutForbidden => 403,
                _ => 409
            }, error.Message);
        }
        catch (WorkspaceWorktreeException error)
        {
            return Failure(409, error.Message);
        }
        catch (Exception error) when (error is WorkspaceStorageException or IOException or UnauthorizedAccessException)
        {
            LogUnavailable(log, error);
            return Failure(503, "Epic could not establish the deletion outcome. Refresh Workspaces before trying again.");
        }
    }

    private static IResult Failure(int status, string message) => Results.Json(new { message }, ModuleContract.Json, statusCode: status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The workspace management request could not read or settle storage.")]
    private static partial void LogUnavailable(ILogger log, Exception error);

    private sealed record DeletionInput(Guid? Receipt, Guid? OperationId);
}
