using Epic.Backlog;
using Epic.Backlog.Domain;
using Epic.Designer.Contracts;
using Epic.Workspace.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Modules.Backlog.Api;

/// <summary>
/// Offers a shared installation's planning operations over HTTP. The hosting platform supplies the caller-scoped
/// application service, workspace access and authorization policies. The local MCP process does not map these routes.
/// </summary>
public static class BacklogEndpoints
{
    /// <summary>
    /// Resolves access to workspace data and attribution for each signed-in request. The platform supplies
    /// the authenticated subject, visibility-filtered catalogue, requirement catalogue and transactional store.
    /// </summary>
    public static IServiceCollection AddBacklogApi(this IServiceCollection services, Func<IServiceProvider, string> subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        services.TryAddSingleton(TimeProvider.System);
        return services.AddScoped<IBacklogOperations>(provider =>
            new BacklogService(provider.GetRequiredService<IPlanStore>(), provider.GetRequiredService<IWorkspaceCatalogQueryService>(),
                provider.GetRequiredService<IRequirementCatalogue>(), provider.GetRequiredService<TimeProvider>(),
                () => subject(provider), provider.GetService<IDesignerDefinitions>(), provider.GetService<IDesignerProcesses>()));
    }

    /// <summary>
    /// Maps the v1 contract. Every write also requires permission to read the affected workspace.
    /// </summary>
    /// <param name="endpoints">Routes of the hosting application.</param>
    /// <param name="onStorageFailure">Lets the host record a cause before the HTTP response drops it.</param>
    public static void MapBacklogApi(this IEndpointRouteBuilder endpoints, Action<HttpContext, Exception>? onStorageFailure = null)
    {
        RouteGroupBuilder api = endpoints.MapGroup("/api/backlog/v1").RequireAuthorization("backlog.read");
        api.MapGet("/catalog", (HttpContext context, [FromServices] IBacklogOperations service, CancellationToken token) =>
            Invoke(context, () => service.CatalogAsync(token)));
        RouteGroupBuilder plan = api.MapGroup("/workspaces/{workspaceId:guid}");
        plan.RequireAuthorization("designer.read");
        plan.MapGet("", (Guid workspaceId, [FromQuery] string? cursor, HttpContext context, [FromServices] IBacklogOperations service, CancellationToken token) =>
            Invoke(context, () => service.ReadPageAsync(workspaceId, token, cursor: cursor)));
        plan.MapGet("/backlogs/{backlogId:guid}", (Guid workspaceId, Guid backlogId, [FromQuery] string? cursor,
            HttpContext context, [FromServices] IBacklogOperations service, CancellationToken token) =>
            Invoke(context, () => service.ReadPageAsync(workspaceId, token, backlogId, cursor)));
        plan.MapPost("/changes", (Guid workspaceId, [FromBody] PlanChange request, HttpContext context, [FromServices] IBacklogOperations service, CancellationToken token) =>
            Invoke(context, () => service.SaveAsync(workspaceId, request, token))).RequireAuthorization("backlog.write");
        plan.MapPost("/requirements", (Guid workspaceId, [FromBody] RequirementChange request, HttpContext context, [FromServices] IBacklogOperations service, CancellationToken token) =>
            Invoke(context, () => service.RequirementAsync(workspaceId, request, token))).RequireAuthorization("backlog.write", "designer.write");
        plan.MapPost("/decisions", (Guid workspaceId, [FromBody] ReviewDecision request, HttpContext context, [FromServices] IBacklogOperations service, CancellationToken token) =>
            Invoke(context, () => service.DecideAsync(workspaceId, request, token))).RequireAuthorization("backlog.write", "backlog.decide");

        Task<IResult> Invoke<T>(HttpContext context, Func<Task<T>> execute) =>
            ExecuteAsync(execute, context, onStorageFailure);
    }

    private static async Task<IResult> ExecuteAsync<T>(Func<Task<T>> execute, HttpContext context, Action<HttpContext, Exception>? onStorageFailure)
    {
        try
        {
            return Results.Ok(await execute().ConfigureAwait(false));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (error is BacklogStorageException or WorkspaceStorageException or DesignerStorageException)
            {
                onStorageFailure?.Invoke(context, error);
                if (HttpMethods.IsPost(context.Request.Method) && error is
                    BacklogStorageException { OutcomeUnknown: false } or
                    WorkspaceStorageException { OutcomeUnknown: false } or
                    DesignerStorageException { OutcomeUnknown: false })
                {
                    return Results.Json(BacklogWriteFailure.NotCommitted, statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            IResult? result = error switch
            {
                PlanningException or DesignerValidationException => Results.BadRequest(),
                BacklogNotFoundException or DesignerNotFoundException => Results.NotFound(),
                BacklogConflictException or DesignerConflictException => Results.Conflict(),
                BacklogAccessException => Results.StatusCode(StatusCodes.Status403Forbidden),
                _ => null
            };
            if (result is null)
            {
                throw;
            }

            return result;
        }
    }
}
