using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Requests;

namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// Reads and writes Designer models through version 1 of the Designer API of the configured host.
/// </summary>
/// <remarks>
/// <para>
/// A read calls its route and answers the record of the service operation. A write is one typed request, which the
/// host runs through its pipeline; a request that the host refused comes back as the failure that the local service
/// would have thrown, with the message of the host.
/// </para>
/// <para>
/// Every request is sent once. A failure before the host could have received a write leaves the outcome known; a
/// failure after that, and an answer that does not belong to the write, leave it unknown.
/// </para>
/// </remarks>
/// <param name="connection">The connection to the host as the signed-in person.</param>
/// <param name="door">The door that the requests of this PC come through, which the host records with each write.</param>
internal sealed class DesignerHost(HostConnection connection, RequestDoor door)
{
    private const int MaximumBytes = 16 * 1024 * 1024;
    private const string Json = "application/json";
    private const string Unconfirmed = "The host did not confirm the change. Read what you changed before you send it again.";
    private const string Unavailable = "The connected Designer is unavailable. Check your connection and sign-in.";
    private const string NotOffered = "This host does not offer version 1 of the Designer API. Choose local storage to work on this PC.";

    private static readonly JsonSerializerOptions s_answers = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    // The input of a request is written as the host's contract reads it: camel-case names; a null member that has a default is
    // left out, because the contract refuses null there, and one without a default is written, because the contract requires it.
    private static readonly JsonSerializerOptions s_requests = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { LeaveOutAbsentOptions } }
    };

    private static readonly Dictionary<string, int> s_versions =
        DesignerRequestTypes.All.ToDictionary(type => type.Name, type => type.Version, StringComparer.Ordinal);

    /// <summary>
    /// Reads one route of the host.
    /// </summary>
    /// <typeparam name="T">The record that the route answers.</typeparam>
    /// <param name="path">The path of the route.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The record.</returns>
    internal Task<T> ReadAsync<T>(string path, CancellationToken cancellationToken) where T : class =>
        ExchangeAsync<T>(path, null, cancellationToken);

    /// <summary>
    /// Asks the host a question that carries a body and changes nothing, such as a dry run.
    /// </summary>
    /// <typeparam name="T">The record that the route answers.</typeparam>
    /// <param name="path">The path of the route.</param>
    /// <param name="body">The body.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    /// <returns>The record.</returns>
    internal Task<T> AskAsync<T>(string path, object body, CancellationToken cancellationToken) where T : class =>
        ExchangeAsync<T>(path, body, cancellationToken);

    /// <summary>
    /// Sends one typed request and answers its receipt when the host committed it.
    /// </summary>
    /// <param name="type">Name of the request type.</param>
    /// <param name="target">Address of what the request acts on.</param>
    /// <param name="expectedVersion">The version the caller read, or <see langword="null"/> for none.</param>
    /// <param name="input">The input record of the request type.</param>
    /// <param name="requestId">ID of the request.</param>
    /// <param name="cancellationToken">Cancels the request. A request that left may still be carried out.</param>
    /// <returns>The receipt of a request that the host applied now or before.</returns>
    /// <exception cref="DesignerValidationException">This build has no such request type, or the host refused the request as invalid.</exception>
    /// <exception cref="DesignerConflictException">The host refused the request as stale or as a reused request ID.</exception>
    /// <exception cref="DesignerNotFoundException">The host has nothing at the target that the caller may see.</exception>
    /// <exception cref="DesignerStorageException">The host could not be reached, failed, or did not confirm the request.</exception>
    internal async Task<DesignerHostReceipt> SendAsync(string type, string target, string? expectedVersion, object input, Guid requestId,
        CancellationToken cancellationToken)
    {
        if (!s_versions.TryGetValue(type, out int version))
        {
            throw SharedHost.NotAvailable();
        }

        var request = new DesignerHostRequest(type, version, requestId, target,
            expectedVersion is null ? null : new Dictionary<string, string> { [DesignerRequestTypes.ExpectedVersion] = expectedVersion },
            JsonSerializer.SerializeToElement(input, input.GetType(), s_requests), door.Name());
        HostAnswer answer;
        try
        {
            answer = await connection.WriteAsync(HttpMethod.Post, DesignerHostPaths.Requests, JsonSerializer.SerializeToUtf8Bytes(request, s_requests),
                MaximumBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (HostSignInRequiredException error)
        {
            throw new DesignerStorageException(error.Message, outcomeUnknown: false, error);
        }
        catch (HostUnavailableException error)
        {
            bool unknown = error.RequestMayHaveArrived;
            throw new DesignerStorageException(unknown ? Unconfirmed : Unavailable, unknown, error);
        }
        catch (OperationCanceledException error) when (cancellationToken.IsCancellationRequested)
        {
            throw new DesignerStorageException(Unconfirmed, outcomeUnknown: true, error);
        }

        switch (answer.Status)
        {
            case 200 when IsJson(answer):
                DesignerHostReceipt receipt = ReceiptOf(answer, type, requestId);
                return receipt.Committed ? receipt : throw DesignerReceiptRefusals.Of(receipt);
            case 404:
                // The route of typed requests exists on every host of version 1, so nothing received the request.
                throw new DesignerStorageException(NotOffered, outcomeUnknown: false);
            case 429:
                throw new DesignerStorageException("The host is busy and did not take the change. Try again later.", outcomeUnknown: false);
            case 400 or 403 or 413 or 415 or 422:
                throw Refusal(answer.Status);
            default:
                throw new DesignerStorageException(Unconfirmed, outcomeUnknown: true);
        }
    }

    /// <summary>
    /// Builds an address from IDs, and refuses an ID that no address can hold as the service refuses it.
    /// </summary>
    /// <param name="address">Writes the address.</param>
    /// <returns>The address.</returns>
    /// <exception cref="DesignerValidationException">An ID is missing, empty or has white space at either end.</exception>
    internal static string Address(Func<string> address)
    {
        try
        {
            return address();
        }
        catch (ArgumentException)
        {
            throw new DesignerValidationException("An ID is required and has no white space at either end.");
        }
    }

    /// <summary>
    /// Writes a version as the precondition carries it.
    /// </summary>
    /// <param name="version">The version, or <see langword="null"/> for none.</param>
    /// <returns>The version in digits, or <see langword="null"/>.</returns>
    internal static string? Version(long? version) => version?.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Finds what a committed request made, by the first effect whose address is of the kind asked for.
    /// </summary>
    /// <typeparam name="T">What the address is read into.</typeparam>
    /// <param name="receipt">The receipt of the request.</param>
    /// <param name="read">Reads an address of one kind.</param>
    /// <returns>The thing.</returns>
    /// <exception cref="DesignerStorageException">The receipt names no such thing.</exception>
    internal static T Made<T>(DesignerHostReceipt receipt, Func<string, T?> read) where T : class =>
        receipt.Effects?.Select(effect => read(effect.Address)).FirstOrDefault(made => made is not null) ?? throw Unanswered(null);

    /// <summary>
    /// Reads back what a committed request made.
    /// </summary>
    /// <typeparam name="T">What is read.</typeparam>
    /// <param name="read">The read.</param>
    /// <returns>What was read.</returns>
    /// <exception cref="DesignerStorageException">The read failed. The change is committed, so its outcome is told as unknown.</exception>
    internal static async Task<T> ReadBackAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception error) when (error is DesignerStorageException or DesignerNotFoundException or DesignerValidationException
            or DesignerConflictException or InvalidOperationException)
        {
            throw Unanswered(error);
        }
    }

    /// <summary>
    /// Builds the failure of a committed request whose result could not be read back.
    /// </summary>
    /// <param name="cause">What went wrong, or <see langword="null"/>.</param>
    /// <returns>The failure.</returns>
    internal static DesignerStorageException Unanswered(Exception? cause) =>
        new("The host applied the change, but what it made could not be read back. Read it again before you change it.", outcomeUnknown: true, cause);

    private async Task<T> ExchangeAsync<T>(string path, object? body, CancellationToken cancellationToken) where T : class
    {
        HostAnswer answer;
        try
        {
            answer = body is null
                ? await connection.ReadAsync(path, Json, MaximumBytes, cancellationToken).ConfigureAwait(false)
                : await connection.WriteAsync(HttpMethod.Post, path, JsonSerializer.SerializeToUtf8Bytes(body, body.GetType(), s_answers), MaximumBytes,
                    cancellationToken).ConfigureAwait(false);
        }
        catch (HostSignInRequiredException error)
        {
            throw new DesignerStorageException(error.Message, outcomeUnknown: false, error);
        }
        catch (HostUnavailableException error)
        {
            throw new DesignerStorageException(Unavailable, outcomeUnknown: false, error);
        }

        if (answer.Status == 200 && IsJson(answer))
        {
            try
            {
                if (JsonSerializer.Deserialize<T>(answer.Body.Span, s_answers) is { } result)
                {
                    return result;
                }
            }
            catch (JsonException error)
            {
                throw new DesignerStorageException("The connected Designer answered with data that local Epic cannot read.", outcomeUnknown: false, error);
            }
        }

        Exception failure = answer.Status switch
        {
            200 => new DesignerStorageException("The connected Designer answered with data that local Epic cannot read.", outcomeUnknown: false),
            404 => await OffersApiAsync(cancellationToken).ConfigureAwait(false)
                ? new DesignerNotFoundException("The workspace or the item is unavailable. Read the list again.")
                : new DesignerStorageException(NotOffered, outcomeUnknown: false),
            409 => new DesignerConflictException("The model on the host changed. Read it again before you change it."),
            400 or 403 or 413 or 415 or 422 => Refusal(answer.Status),
            _ => new DesignerStorageException($"The connected Designer answered with status {answer.Status}. Try again later.", outcomeUnknown: false)
        };
        throw failure;
    }

    // A 404 is a thing that does not exist on a host that states the contract, and a missing API on any other host.
    private async Task<bool> OffersApiAsync(CancellationToken cancellationToken)
    {
        HostAnswer answer;
        try
        {
            answer = await connection.ReadAsync(DesignerHostPaths.Contract, Json, 64 * 1024, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HostSignInRequiredException or HostUnavailableException)
        {
            throw new DesignerStorageException(Unavailable, outcomeUnknown: false, error);
        }

        try
        {
            return answer.Status == 200 && IsJson(answer)
                && JsonSerializer.Deserialize<DesignerHostContract>(answer.Body.Span, s_answers) is { Version: >= 1 };
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static DesignerHostReceipt ReceiptOf(HostAnswer answer, string type, Guid requestId)
    {
        try
        {
            if (JsonSerializer.Deserialize<DesignerHostReceipt>(answer.Body.Span, s_answers) is { } receipt
                && receipt.RequestId == requestId && string.Equals(receipt.Type, type, StringComparison.Ordinal))
            {
                return receipt;
            }
        }
        catch (JsonException error)
        {
            throw new DesignerStorageException(Unconfirmed, outcomeUnknown: true, error);
        }

        // An answer for another request says nothing about this one.
        throw new DesignerStorageException(Unconfirmed, outcomeUnknown: true);
    }

    private static DesignerValidationException Refusal(int status) => status == 403
        ? new DesignerValidationException("The host refused this for the signed-in person.")
        : new DesignerValidationException("The host refused the request as invalid. Check the values and send it again.");

    private static bool IsJson(HostAnswer answer) => string.Equals(answer.MediaType, Json, StringComparison.OrdinalIgnoreCase);

    private static void LeaveOutAbsentOptions(JsonTypeInfo typeInfo)
    {
        foreach (JsonPropertyInfo property in typeInfo.Properties)
        {
            if (property.AssociatedParameter is { HasDefaultValue: true })
            {
                property.ShouldSerialize = static (_, value) => value is not null;
            }
        }
    }
}
