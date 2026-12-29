using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Designer.Contracts;
using Epic.Infra.Hosted.SignIn;
using Epic.Requests;

namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// Sends one typed Designer request to the host and answers what it made. Every write of a connected PC goes through it.
/// </summary>
/// <remarks>
/// <para>
/// The request gets its ID on this PC, before the first send. When the host does not confirm it, the identical request
/// is sent once more: the host answers a repeat from its record, so that settles the outcome and applies nothing twice.
/// Both sends go out as the same sign-in, or the second is not sent.
/// </para>
/// <para>
/// Only two answers to the repeat settle the outcome: that the request was applied, and that no send of it was. Every
/// other answer says something about the repeat alone, so the outcome of the first send stays unknown.
/// </para>
/// <para>
/// A refusal becomes the failure that the services of this PC throw for the same fault, so a tool reports both alike.
/// </para>
/// </remarks>
/// <param name="host">The Designer API of the host.</param>
internal sealed class DesignerHostRequests(DesignerHost host)
{
    // A contract has no null: a member without a value is left out.
    private static readonly JsonSerializerOptions s_input = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Sends a request and waits for its receipt.
    /// </summary>
    /// <typeparam name="TInput">The input record of the request type.</typeparam>
    /// <param name="type">The name of the request type.</param>
    /// <param name="target">The address that the request acts on.</param>
    /// <param name="input">The input. A member without a value is left out.</param>
    /// <param name="cancellationToken">Cancels the request. A request that left may still be carried out.</param>
    /// <param name="requestId">The ID that repeats the request, or null for a new one.</param>
    /// <param name="preconditions">The versions that were read, or null for none.</param>
    /// <returns>The effects and the difference that the receipt names, for a first send and for a repeat.</returns>
    /// <exception cref="DesignerValidationException">The host refused the request as invalid, or does not offer its type.</exception>
    /// <exception cref="DesignerNotFoundException">The host has nothing at an address or ID of the request.</exception>
    /// <exception cref="DesignerConflictException">What the request was built on changed, or its ID is used.</exception>
    /// <exception cref="DesignerStorageException">The host could not be reached, refused the person, or did not confirm the outcome.</exception>
    internal async Task<RequestMade> SendAsync<TInput>(string type, string target, TInput input, CancellationToken cancellationToken,
        Guid? requestId = null, IReadOnlyDictionary<string, string>? preconditions = null) where TInput : class
    {
        var envelope = new RequestEnvelope(type, 1, requestId ?? Guid.NewGuid(), target,
            preconditions is null ? null : JsonSerializer.SerializeToElement(preconditions), JsonSerializer.SerializeToElement(input, s_input));
        using var scope = SignInScope.BeginIfNeeded();
        try
        {
            return Read(await host.SendAsync(envelope, cancellationToken).ConfigureAwait(false));
        }
        catch (DesignerStorageException error) when (error.OutcomeUnknown && !cancellationToken.IsCancellationRequested)
        {
            return await RepeatAsync(envelope, cancellationToken).ConfigureAwait(false);
        }
    }

    // The first send may have been applied. A repeat that the host refuses, or never gets, leaves that open.
    private async Task<RequestMade> RepeatAsync(RequestEnvelope envelope, CancellationToken cancellationToken)
    {
        JsonElement receipt;
        try
        {
            receipt = await host.SendAsync(envelope, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is DesignerValidationException or DesignerStorageException { OutcomeUnknown: false })
        {
            throw new DesignerStorageException(DesignerHost.Unconfirmed, outcomeUnknown: true, error);
        }

        return Text(receipt, "outcome") is "applied" or "already_applied" or "not_committed"
            ? Read(receipt)
            : throw new DesignerStorageException(DesignerHost.Unconfirmed, outcomeUnknown: true, Refusal(receipt));
    }

    private static RequestMade Read(JsonElement receipt) => Text(receipt, "outcome") switch
    {
        "applied" or "already_applied" => new([.. Effects(receipt)], Text(receipt, "difference") ?? ""),
        "rejected" or "not_committed" => throw Refusal(receipt),
        _ => throw new DesignerStorageException(DesignerHost.Unconfirmed, outcomeUnknown: true)
    };

    private static IEnumerable<RequestEffect> Effects(JsonElement receipt)
    {
        if (!receipt.TryGetProperty("effects", out JsonElement effects) || effects.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (JsonElement effect in effects.EnumerateArray())
        {
            if (Text(effect, "kind") is { } kind && Text(effect, "address") is { } address)
            {
                yield return new(kind, address, Text(effect, "previousRevision"), Text(effect, "revision"))
                {
                    Name = Text(effect, "name"),
                    Reason = Text(effect, "reason")
                };
            }
        }
    }

    private static Exception Refusal(JsonElement receipt)
    {
        string message = Text(receipt, "message") ?? "The host refused the request.";
        return Text(receipt, "code") switch
        {
            "unknown_type" or "unsupported_version" or "contract_retired" =>
                new DesignerValidationException("The host does not offer this change. Update the host or local Epic, or choose local storage."),
            "not_found" => new DesignerNotFoundException(message),
            "head_changed" => new DesignerConflictException(message),
            "already_exists" => new DesignerConflictException(message, DesignerConflictReason.AlreadyExists),
            "request_id_reused" => new DesignerConflictException(message, DesignerConflictReason.KeyReused),
            "not_allowed" or "declined" or "cannot_ask" or "budget_spent" or "storage_unavailable" =>
                new DesignerStorageException(message, outcomeUnknown: false),
            "outcome_unknown" => new DesignerStorageException(message, outcomeUnknown: true),
            _ => new DesignerValidationException(Text(receipt, "field") is { } field ? $"{message} ({field})" : message)
        };
    }

    private static string? Text(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement member) && member.ValueKind == JsonValueKind.String
            ? member.GetString()
            : null;
}
