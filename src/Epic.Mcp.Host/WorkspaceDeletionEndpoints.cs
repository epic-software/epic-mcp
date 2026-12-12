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
                bool canDelete = authorization.Allows(WorkspaceActions.Delete);
                return Task.FromResult(Results.Json(new
                {
                    workspaces = catalog.ListWorkspaces(WorkspaceCatalogScope.OrganizationId, cancellationToken),
                    canDelete,
                    pending = canDelete ? deletion.Pending(authorization.Allows(WorkspaceActions.Checkout)) : []
                }, ModuleContract.Json));
            }));
        routes.MapPost("/{workspaceId:guid}/deletion/preview", (Guid workspaceId, ICapabilityAuthorization authorization, CancellationToken cancellationToken) =>
            RunAsync(authorization, log, WorkspaceActions.Delete, async () =>
            {
                authorization.Demand(WorkspaceActions.Read);
                WorkspaceDeletionPreview preview = await deletion.PreviewAsync(workspaceId,
                    authorization.Allows(WorkspaceActions.Checkout), cancellationToken);
                return Results.Json(preview, ModuleContract.Json);
            }));
        routes.MapPost("/{workspaceId:guid}/deletion", (Guid workspaceId, DeletionInput input, ICapabilityAuthorization authorization,
            CancellationToken cancellationToken) => RunAsync(authorization, log, WorkspaceActions.Delete, async () =>
            {
                authorization.Demand(WorkspaceActions.Read);
                bool retry = input.OperationId is not null;
                if (input.Receipt.HasValue == retry || (input.Receipt ?? input.OperationId) is not { } operationId || operationId == Guid.Empty)
                {
                    return Failure(ModuleFailure.Validation, "Supply the confirmed receipt or the retained operation ID.", WriteOutcome.Rejected);
                }

                WorkspaceDeletionStatus outcome = await deletion.DeleteAsync(workspaceId, operationId, retry,
                    authorization.Allows(WorkspaceActions.Checkout), cancellationToken);
                return Results.Json(outcome, ModuleContract.Json, statusCode: outcome.CleanupPending || outcome.RecoveryPending ? 202 : 200);
            }));
        routes.MapGet("/{workspaceId:guid}/deletion/{operationId:guid}",
            (Guid workspaceId, Guid operationId, ICapabilityAuthorization authorization) =>
            RunAsync(authorization, log, WorkspaceActions.Delete, () =>
            {
                authorization.Demand(WorkspaceActions.Read);
                WorkspaceDeletionStatus outcome = deletion.Status(workspaceId, operationId, authorization.Allows(WorkspaceActions.Checkout));
                return Task.FromResult(Results.Json(outcome, ModuleContract.Json));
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
            return Failure(ModuleFailure.Forbidden, "Workspace management is not authorized.", WriteOutcome.Rejected);
        }
        catch (OperationBudgetExceededException)
        {
            return Failure(ModuleFailure.Throttled, "Wait before trying workspace management again.", WriteOutcome.Rejected);
        }
        catch (WorkspaceDeletionException error)
        {
            return error.Failure switch
            {
                WorkspaceDeletionFailure.Unavailable => Failure(ModuleFailure.NotFound, error.Message),
                WorkspaceDeletionFailure.CheckoutForbidden => Failure(ModuleFailure.Forbidden, error.Message, WriteOutcome.Rejected),
                WorkspaceDeletionFailure.Busy => Failure(ModuleFailure.Conflict, error.Message, WriteOutcome.Rejected, "workspace-deletion-busy"),
                WorkspaceDeletionFailure.StaleApproval => Failure(ModuleFailure.Conflict, error.Message, WriteOutcome.Rejected, "workspace-deletion-stale"),
                WorkspaceDeletionFailure.Restored => Failure(ModuleFailure.Conflict, error.Message, WriteOutcome.NotCommitted, "workspace-deletion-restored"),
                _ => Failure(ModuleFailure.Conflict, error.Message, code: "workspace-deletion-conflict")
            };
        }
        catch (WorkspaceWorktreeException error)
        {
            return Failure(ModuleFailure.Conflict, error.Message, code: "workspace-deletion-recovery");
        }
        catch (Exception error) when (error is WorkspaceStorageException or IOException or UnauthorizedAccessException)
        {
            LogUnavailable(log, error);
            return Failure(ModuleFailure.Unavailable, "Epic could not establish the deletion outcome. Check the same operation before retrying.", WriteOutcome.Unknown);
        }
    }

    private static IResult Failure(ModuleFailure failure, string message, WriteOutcome? outcome = null, string? code = null) =>
        UiEndpoints.Failure(code is null ? ToolFailure.Create(failure, message, outcome) : new ToolFailure(code, failure, message, outcome));

    [LoggerMessage(Level = LogLevel.Warning, Message = "The workspace management request could not read or settle storage.")]
    private static partial void LogUnavailable(ILogger log, Exception error);

    private sealed record DeletionInput(Guid? Receipt, Guid? OperationId);
}
