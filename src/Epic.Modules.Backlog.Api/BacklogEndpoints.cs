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
    public static void MapBacklogApi(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder api = endpoints.MapGroup("/api/backlog/v1").RequireAuthorization("backlog.read");
        api.MapGet("/catalog", ([FromServices] IBacklogOperations service, CancellationToken token) =>
            Invoke(() => service.CatalogAsync(token)));
        RouteGroupBuilder plan = api.MapGroup("/workspaces/{workspaceId:guid}");
        plan.RequireAuthorization("designer.read");
        plan.MapGet("", (Guid workspaceId, [FromServices] IBacklogOperations service, CancellationToken token) =>
            Invoke(() => service.ReadAsync(workspaceId, token)));
        plan.MapGet("/backlogs/{backlogId:guid}", (Guid workspaceId, Guid backlogId, [FromServices] IBacklogOperations service, CancellationToken token) =>
            Invoke(() => service.ReadAsync(workspaceId, token, backlogId)));
        plan.MapPost("/changes", (Guid workspaceId, [FromBody] PlanChange request, [FromServices] IBacklogOperations service, CancellationToken token) =>
            Invoke(() => service.SaveAsync(workspaceId, request, token))).RequireAuthorization("backlog.write");
        plan.MapPost("/requirements", (Guid workspaceId, [FromBody] RequirementChange request, [FromServices] IBacklogOperations service, CancellationToken token) =>
            Invoke(() => service.RequirementAsync(workspaceId, request, token))).RequireAuthorization("backlog.write", "designer.write");
        plan.MapPost("/decisions", (Guid workspaceId, [FromBody] ReviewDecision request, [FromServices] IBacklogOperations service, CancellationToken token) =>
            Invoke(() => service.DecideAsync(workspaceId, request, token))).RequireAuthorization("backlog.write", "backlog.decide");
    }

    private static async Task<IResult> Invoke<T>(Func<Task<T>> execute)
    {
        try
        {
            return Results.Ok(await execute().ConfigureAwait(false));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            IResult? result = error switch
            {
                PlanningException or DesignerValidationException => Results.BadRequest(),
                BacklogNotFoundException or DesignerNotFoundException => Results.NotFound(),
                BacklogConflictException or DesignerConflictException => Results.Conflict(),
                BacklogAccessException => Results.StatusCode(StatusCodes.Status403Forbidden),
                BacklogStorageException or WorkspaceStorageException or DesignerStorageException => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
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
