using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Mcp;
using Epic.Modules.Designer.Api.Hosting;
using Epic.Modules.Designer.Api.Wire;
using Epic.Requests;
using Epic.Workspace.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Modules.Designer.Api;

/// <summary>
/// Offers the Designer models of a shared installation over HTTP: a typed read per read operation of the services and
/// one route that takes typed requests. The Designer module registers the four Designer services and the pipeline of
/// typed requests, once for the whole installation; the hosting platform supplies the workspace catalogue those
/// services read, the authorization policies and the signed-in subject. The local MCP process does not map these routes.
/// </summary>
/// <remarks>
/// <para>
/// A read answers the record of its service operation as JSON. A workspace that the installation's catalogue does not
/// serve and a thing that does not exist are both answered with 404 and no body. The services are not told who asks,
/// so every caller with <see cref="ReadPolicy"/> reads every workspace that the catalogue serves.
/// </para>
/// <para>
/// <c>GET /catalog</c> lists those workspaces, as the catalogue of the installation answers them for the request, so a
/// PC can offer them to choose from. The contract states the route with <c>catalog</c>.
/// </para>
/// <para>
/// A refusal of a read or a dry run as invalid (400) or as a conflict (409) carries the reason the service gave, as
/// <c>{"message":"..."}</c>.
/// </para>
/// <para>
/// A host whose storage keeps evidence also has the routes of the Git sources, the assessments, the traces and the
/// work-item links. They are mapped when <see cref="IDesignerEvidenceRecords"/> is registered, and the contract then says so.
/// </para>
/// <para>
/// A write is a typed request. It runs through the pipeline as a request of <see cref="RequestDoor.Http"/>, with the
/// signed-in subject as its asker; the body names neither. The answer is the receipt as the pipeline wrote it: a
/// refusal is a normal answer with status 200, not an HTTP error.
/// </para>
/// </remarks>
public static class DesignerEndpoints
{
    /// <summary>
    /// The path that every route of version 1 starts with.
    /// </summary>
    public const string Root = "/api/designer/v1";

    /// <summary>
    /// The policy that every route demands.
    /// </summary>
    public const string ReadPolicy = "designer.read";

    /// <summary>
    /// The policy that the route of typed requests demands in addition to <see cref="ReadPolicy"/>.
    /// </summary>
    public const string WritePolicy = "designer.write";

    // The answers keep one form whatever JSON options the host sets for its other routes.
    private static readonly JsonSerializerOptions s_answers = new(JsonSerializerDefaults.Web);

    // A body is read strictly: every member it needs, no member it does not know and no member twice.
    private static readonly JsonSerializerOptions s_bodies = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    /// <summary>
    /// Registers what the routes need besides the services of the host: the subject that a typed request records as
    /// its asker, and the operations a request runs on, unless the host registered them itself.
    /// </summary>
    /// <param name="services">The services of the host.</param>
    /// <param name="subject">Reads the signed-in subject from the services of a request.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddDesignerApi(this IServiceCollection services, Func<IServiceProvider, string> subject)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(subject);
        services.AddSingleton(new DesignerApiSubject(subject));
        services.TryAddScoped(provider => ActivatorUtilities.CreateInstance<DesignerRequestOperations>(provider));
        return services;
    }

    /// <summary>
    /// Maps version 1 of the contract. Every route demands <see cref="ReadPolicy"/>; the route of typed requests also
    /// demands <see cref="WritePolicy"/>.
    /// </summary>
    /// <param name="endpoints">Routes of the hosting application.</param>
    /// <param name="onStorageFailure">Lets the host record a cause before the HTTP response drops it.</param>
    public static void MapDesignerApi(this IEndpointRouteBuilder endpoints, Action<HttpContext, Exception>? onStorageFailure = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        bool evidence = endpoints.ServiceProvider.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IDesignerEvidenceRecords));
        RouteGroupBuilder api = endpoints.MapGroup(Root).RequireAuthorization(ReadPolicy);
        api.MapGet("/contract", () => Results.Json(new DesignerApiContract(DesignerApiContract.CurrentVersion, evidence, Catalog: true), s_answers));
        // The services find a workspace in every organization of the catalogue, so the list names every one of them too.
        api.MapGet("/catalog", (HttpContext context, [FromServices] IWorkspaceCatalogQueryService catalog, CancellationToken token) =>
            AnswerAsync(context, () => Task.FromResult(new DesignerWorkspaceCatalog([.. catalog.ListWorkspaces(organizationId: null, token)
                .Select(workspace => new DesignerWorkspaceEntry(workspace.Id, workspace.Code, workspace.Name))])), onStorageFailure));
        api.MapPost("/requests", (HttpContext context, [FromServices] RequestPipeline<DesignerRequestOperations> pipeline,
                [FromServices] DesignerRequestOperations operations, [FromServices] ICapabilityAuthorization authorization,
                [FromServices] DesignerApiSubject subject, CancellationToken token) =>
                RunAsync(context, pipeline, operations, authorization, subject, onStorageFailure, token))
            .RequireAuthorization(WritePolicy);

        RouteGroupBuilder workspace = api.MapGroup("/workspaces/{workspaceId:guid}");
        workspace.MapGet("/domains", (Guid workspaceId, HttpContext context, [FromServices] IDesignerDefinitions definitions, CancellationToken token) =>
            Answer(context, () => definitions.ListDomainsAsync(workspaceId, token)));
        workspace.MapGet("/domains/{domainId}", (Guid workspaceId, string domainId, HttpContext context,
            [FromServices] IDesignerDefinitions definitions, CancellationToken token) =>
            Answer(context, () => definitions.ReadDomainAsync(workspaceId, domainId, token)));
        workspace.MapGet("/domains/{domainId}/scenarios", (Guid workspaceId, string domainId, HttpContext context,
            [FromServices] IDesignerProcesses processes, CancellationToken token) =>
            Answer(context, () => processes.ListScenariosAsync(workspaceId, domainId, token)));
        workspace.MapGet("/domains/{domainId}/scenario-choices", (Guid workspaceId, string domainId, HttpContext context,
            [FromServices] IDesignerProcesses processes, CancellationToken token) =>
            Answer(context, () => processes.ListScenarioChoicesAsync(workspaceId, domainId, token)));
        workspace.MapGet("/domains/{domainId}/flows", (Guid workspaceId, string domainId, HttpContext context,
            [FromServices] IDesignerProcesses processes, CancellationToken token) =>
            Answer(context, () => processes.ListFlowsAsync(workspaceId, domainId, token)));
        workspace.MapGet("/domains/{domainId}/flows/{flowId:guid}", (Guid workspaceId, string domainId, Guid flowId, HttpContext context,
            [FromServices] IDesignerProcesses processes, CancellationToken token) =>
            Answer(context, () => processes.ReadFlowAsync(workspaceId, domainId, flowId, token)));
        workspace.MapGet("/requirements", (Guid workspaceId, HttpContext context, [FromServices] IDesignerRequirements requirements,
            CancellationToken token) =>
            Answer(context, () => requirements.ListRequirementsAsync(workspaceId, token)));
        workspace.MapPost("/scenario-previews", (Guid workspaceId, HttpContext context, [FromServices] IDesignerScenarioCreation creation,
            CancellationToken token) =>
            PreviewAsync(workspaceId, context, creation, onStorageFailure, token));
        if (evidence)
        {
            MapEvidence(workspace, onStorageFailure);
        }

        Task<IResult> Answer<T>(HttpContext context, Func<Task<T>> read) => AnswerAsync(context, read, onStorageFailure);
    }

    // What PCs recorded, as it was recorded. No route asks a provider.
    private static void MapEvidence(RouteGroupBuilder workspace, Action<HttpContext, Exception>? onStorageFailure)
    {
        workspace.MapGet("/sources", (Guid workspaceId, [FromQuery] int? skip, HttpContext context, [FromServices] IDesignerSourceRecords sources,
            CancellationToken token) => Answer(context, () => sources.ListAsync(workspaceId, skip ?? 0, token)));
        workspace.MapGet("/sources/{sourceId:guid}", (Guid workspaceId, Guid sourceId, [FromQuery(Name = "ref")] string? refName, HttpContext context,
            [FromServices] IDesignerSourceRecords sources, CancellationToken token) =>
            Answer(context, () => sources.ReadAsync(workspaceId, sourceId, refName, token)));
        workspace.MapGet("/updates/{updateId:guid}", (Guid workspaceId, Guid updateId, HttpContext context,
            [FromServices] IDesignerEvidenceRecords evidence, CancellationToken token) =>
            Answer(context, () => evidence.ReadUpdateAsync(workspaceId, updateId, token)));
        workspace.MapGet("/steps/{stepId:guid}/requirements/{requirementId}/updates", (Guid workspaceId, Guid stepId, string requirementId,
            [FromQuery] Guid sourceId, [FromQuery(Name = "ref")] string refName, [FromQuery] int? before, HttpContext context,
            [FromServices] IDesignerEvidenceRecords evidence, CancellationToken token) =>
            Answer(context, () => evidence.ReadHistoryAsync(workspaceId, stepId, requirementId, sourceId, refName, before, token)));
        workspace.MapGet("/domains/{domainId}/scenarios/{scenarioId}/trace", (Guid workspaceId, string domainId, string scenarioId,
            HttpContext context, [FromServices] IDesignerTraces traces, CancellationToken token) =>
            Answer(context, () => traces.ReadScenarioTraceAsync(workspaceId, domainId, scenarioId, token)));
        workspace.MapGet("/domains/{domainId}/scenarios/{scenarioId}/work-items", (Guid workspaceId, string domainId, string scenarioId,
            HttpContext context, [FromServices] IDesignerWorkItemRecords workItems, CancellationToken token) =>
            Answer(context, () => workItems.ReadScenarioAsync(workspaceId, domainId, scenarioId, token)));
        workspace.MapGet("/requirements/{requirementId}/trace", (Guid workspaceId, string requirementId, HttpContext context,
            [FromServices] IDesignerTraces traces, CancellationToken token) =>
            Answer(context, () => traces.ReadRequirementAsync(workspaceId, requirementId, token)));

        Task<IResult> Answer<T>(HttpContext context, Func<Task<T>> read) => AnswerAsync(context, read, onStorageFailure);
    }

    // A dry run reads only. The plan names its workspace itself, and it must be the workspace of the route.
    private static async Task<IResult> PreviewAsync(Guid workspaceId, HttpContext context, IDesignerScenarioCreation creation,
        Action<HttpContext, Exception>? onStorageFailure, CancellationToken token)
    {
        ScenarioCreationPlan? plan = await ReadBodyAsync<ScenarioCreationPlan>(context, token).ConfigureAwait(false);
        return plan is null || plan.WorkspaceId != workspaceId
            ? Results.BadRequest()
            : await AnswerAsync(context, () => creation.PreviewAsync(plan, token), onStorageFailure).ConfigureAwait(false);
    }

    // The door and the asker come from the route and the sign-in, never from the request itself. A shared host records
    // who asked, so a sign-in without a subject changes nothing.
    private static async Task<IResult> RunAsync(HttpContext context, RequestPipeline<DesignerRequestOperations> pipeline,
        DesignerRequestOperations operations, ICapabilityAuthorization authorization, DesignerApiSubject subject,
        Action<HttpContext, Exception>? onStorageFailure, CancellationToken token)
    {
        string asker = subject.Of(context.RequestServices);
        if (string.IsNullOrWhiteSpace(asker))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        DesignerRequestBody? body = await ReadBodyAsync<DesignerRequestBody>(context, token).ConfigureAwait(false);
        if (body is null)
        {
            return Results.BadRequest();
        }

        var origin = new RequestOrigin(RequestDoor.Http, asker);
        RequestReceipt receipt = await pipeline.RunAsync(body.Envelope(), origin, authorization, operations, token).ConfigureAwait(false);
        if (receipt.Cause is { } cause && receipt.Code is RequestCode.StorageUnavailable or RequestCode.OutcomeUnknown)
        {
            onStorageFailure?.Invoke(context, cause);
        }

        return Results.Text(receipt.ToJson(), "application/json", Encoding.UTF8);
    }

    private static async Task<T?> ReadBodyAsync<T>(HttpContext context, CancellationToken token) where T : class
    {
        if (!context.Request.HasJsonContentType())
        {
            return null;
        }

        try
        {
            return await context.Request.ReadFromJsonAsync<T>(s_bodies, token).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // A charset that no encoding has, such as charset=bogus, is a body that cannot be read.
            return null;
        }
    }

    private static async Task<IResult> AnswerAsync<T>(HttpContext context, Func<Task<T>> read, Action<HttpContext, Exception>? onStorageFailure)
    {
        try
        {
            return Results.Json(await read().ConfigureAwait(false), s_answers);
        }
        catch (Exception error) when (error is DesignerStorageException or WorkspaceStorageException)
        {
            onStorageFailure?.Invoke(context, error);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        catch (DesignerNotFoundException)
        {
            // A thing that does not exist and one the caller may not see get the same answer.
            return Results.NotFound();
        }
        catch (DesignerValidationException error)
        {
            return Results.Json(new DesignerApiRefusal(error.Message), s_answers, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (DesignerConflictException error)
        {
            return Results.Json(new DesignerApiRefusal(error.Message), s_answers, statusCode: StatusCodes.Status409Conflict);
        }
    }
}
