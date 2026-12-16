using System.Text.Json;
using Epic.Backlog.Domain;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Backlog.Data.Remote;

/// <summary>
/// Binds the connected operations to the same signed-in transport as Index. No local store participates.
/// </summary>
public static class BacklogRemoteRegistration
{
    /// <summary>
    /// Keeps connected operations separate from the local application even when both hold the same workspace.
    /// </summary>
    public static void AddBacklogDataRemote(this IServiceCollection services) =>
        services.AddKeyedSingleton<IBacklogOperations, RemoteBacklog>(BacklogStorage.Connected);
}

/// <summary>
/// Reads and writes one version of the Backlog contract over the configured host connection.
/// </summary>
internal sealed class RemoteBacklog(HostConnection host, TimeProvider? clock = null) : IBacklogOperations
{
    private const int MaximumBytes = 16 * 1024 * 1024;
    private const string Root = "/api/backlog/v1";
    private const string Unconfirmed = "The host did not confirm the change. Read the same connected backlog before retrying with the original operation ID.";
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    /// <summary>
    /// Embedded review records use the same required members and nullability as top-level responses.
    /// </summary>
    internal static JsonSerializerOptions Json => s_json;

    // A reply authorizing a retry must be unambiguous. Keep these constraints local to the failure contract.
    private static readonly JsonSerializerOptions s_failureJson = new(s_json)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    /// <inheritdoc />
    public Task<BacklogCatalog> CatalogAsync(CancellationToken cancellationToken) =>
        Exchange<BacklogCatalog>(Root + "/catalog", null, catalog =>
            catalog.Workspaces.All(w => w is not null && w.Id != Guid.Empty && !string.IsNullOrWhiteSpace(w.Name)) &&
            catalog.Workspaces.DistinctBy(w => w.Id).Count() == catalog.Workspaces.Length, cancellationToken);

    /// <inheritdoc />
    public async Task<BacklogView> ReadAsync(Guid workspaceId, CancellationToken cancellationToken, Guid? backlogId = null)
    {
        // A slow peer cannot renew the full read budget by returning another continuation.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(100), clock ?? TimeProvider.System);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            return await CompleteAsync(workspaceId, backlogId, lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException error) when (lifetime.IsCancellationRequested)
        {
            throw new BacklogStorageException("The connected review took too long. Read the backlog again.", false, error);
        }
    }

    private async Task<BacklogView> CompleteAsync(Guid workspaceId, Guid? backlogId, CancellationToken cancellationToken)
    {
        BacklogView view = await ReadPageAsync(workspaceId, cancellationToken, backlogId).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (view.Page is null)
        {
            return view;
        }

        var pages = new ReviewPages(view);
        pages.Add(view);
        while (view.Page?.Next is { } cursor)
        {
            cancellationToken.ThrowIfCancellationRequested();
            view = await ReadPageAsync(workspaceId, cancellationToken, backlogId, cursor).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            pages.Add(view);
        }

        cancellationToken.ThrowIfCancellationRequested();
        BacklogView complete = pages.Complete();
        cancellationToken.ThrowIfCancellationRequested();
        return complete;
    }

    /// <inheritdoc />
    public Task<BacklogView> ReadPageAsync(Guid workspaceId, CancellationToken cancellationToken, Guid? backlogId = null, string? cursor = null) =>
        Exchange<BacklogView>(Path(workspaceId) + (backlogId is null ? "" : $"/backlogs/{backlogId:D}"), null,
            view => ReviewPages.Matches(view, workspaceId, backlogId ?? workspaceId, cursor), cancellationToken, cursor);

    /// <inheritdoc />
    public Task<PlanReceipt> SaveAsync(Guid workspaceId, PlanChange change, CancellationToken cancellationToken) =>
        Write(workspaceId, change.CreateBacklog is null ? change.BacklogId ?? workspaceId : change.OperationId,
            "changes", change.OperationId, change, cancellationToken);

    /// <inheritdoc />
    public Task<PlanReceipt> DecideAsync(Guid workspaceId, ReviewDecision decision, CancellationToken cancellationToken) =>
        Write(workspaceId, decision.BacklogId ?? workspaceId, "decisions", decision.OperationId, decision, cancellationToken);

    /// <inheritdoc />
    public Task<RequirementReceipt> RequirementAsync(Guid workspaceId, RequirementChange requirement, CancellationToken cancellationToken) =>
        Exchange<RequirementReceipt>(Path(workspaceId) + "/requirements", requirement, receipt =>
            receipt.WorkspaceId == workspaceId && receipt.OperationId == requirement.OperationId && receipt.SubmittedId == requirement.Id
            && string.Equals(receipt.Requirement.Id, requirement.Id?.Trim(), StringComparison.OrdinalIgnoreCase)
            && receipt.Requirement.Description == requirement.Description?.Trim()
            && !string.IsNullOrWhiteSpace(receipt.Requirement.DescriptionVersion), cancellationToken);

    private Task<PlanReceipt> Write(Guid workspaceId, Guid backlogId, string action, Guid operationId, object request, CancellationToken cancellationToken) =>
        Exchange<PlanReceipt>(Path(workspaceId) + "/" + action, request, receipt =>
            receipt.WorkspaceId == workspaceId && receipt.BacklogId == backlogId && receipt.OperationId == operationId && receipt.Revision > 0, cancellationToken);

    private static string Path(Guid id) => id == Guid.Empty ? throw new PlanningException("A workspace is required.") : $"{Root}/workspaces/{id:D}";

    private static bool DidNotCommit(HostAnswer answer)
    {
        if (!string.Equals(answer.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            return JsonSerializer.Deserialize<BacklogWriteFailure>(answer.Body.Span, s_failureJson) == BacklogWriteFailure.NotCommitted;
        }
        catch (JsonException)
        {
            // An intermediary can return an unrelated or incomplete 503 after the host committed the write.
            return false;
        }
    }

    private async Task<T> Exchange<T>(string path, object? body, Func<T, bool> matches, CancellationToken cancellationToken, string? cursor = null) where T : class
    {
        bool write = body is not null;
        HostAnswer answer;
        try
        {
            answer = body is null
                ? await host.ReadAsync(path, cursor is null ? [] : [new("cursor", cursor)], "application/json", MaximumBytes, cancellationToken)
                    .ConfigureAwait(false)
                : await host.WriteAsync(HttpMethod.Post, path, JsonSerializer.SerializeToUtf8Bytes(body, s_json), MaximumBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (HostSignInRequiredException error)
        {
            throw new BacklogAccessException(error.Message, error);
        }
        catch (HostUnavailableException error)
        {
            bool unknown = write && error.RequestMayHaveArrived;
            throw new BacklogStorageException(unknown ? Unconfirmed : "The connected Backlog is unavailable. Check your connection and sign-in.", unknown, error);
        }
        catch (OperationCanceledException error) when (write && cancellationToken.IsCancellationRequested)
        {
            throw new BacklogStorageException(Unconfirmed, true, error);
        }

        switch (answer.Status)
        {
            case 400 or 422:
                throw new PlanningException("The host rejected the planning data. Check the required fields and linked records.");
            case 413:
                throw new PlanningException("The planning request exceeds the host's size limit. Reduce the change before submitting it again.");
            case 403:
                throw new BacklogAccessException("Access to the connected Backlog was refused.");
            case 404 when path.EndsWith("/catalog", StringComparison.Ordinal):
                throw new BacklogStorageException("This host does not offer Backlog API v1. Choose local storage to work on this PC.");
            case 404:
                throw new BacklogNotFoundException();
            case 409 or 412:
                throw new BacklogConflictException("The connected plan changed or this operation ID is in use. Refresh before editing.");
            case 429:
                throw new BacklogStorageException("The host is busy. Try again later.");
            case 503 when write && DidNotCommit(answer):
                throw new BacklogStorageException("The host could not start or complete the change. Retry the same request.");
        }

        if (answer.Status is 200 or 201 && string.Equals(answer.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (JsonSerializer.Deserialize<T>(answer.Body.Span, s_json) is { } result && matches(result))
                {
                    return result;
                }
            }
            catch (JsonException error)
            {
                throw new BacklogStorageException(write ? Unconfirmed : "The connected Backlog response was invalid.", write, error);
            }
        }

        throw new BacklogStorageException(write ? Unconfirmed : "The connected Backlog did not return the requested data.", write);
    }
}
