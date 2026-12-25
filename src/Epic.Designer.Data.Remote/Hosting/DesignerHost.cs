using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Designer.Contracts;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Requests;

namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// Reads Designer models through version 1 of the Designer API of the configured host, and sends it typed requests
/// that a caller built.
/// </summary>
/// <remarks>
/// <para>
/// A read calls its route and answers the record of the service operation.
/// </para>
/// <para>
/// A typed request is sent as the caller built it, with the caller's request ID, so that a caller who does not know
/// the outcome can send the same request again. The receipt comes back as the host wrote it, whatever its outcome: this
/// class does not read a refusal as a failure, and it reads nothing back. A failure before the host could have
/// received the request leaves its outcome known; a failure after that, and an answer that does not belong to the
/// request, leave it unknown.
/// </para>
/// </remarks>
/// <param name="connection">The connection to the host as the signed-in person.</param>
internal sealed class DesignerHost(HostConnection connection)
{
    private const int MaximumBytes = 16 * 1024 * 1024;
    private const int MaximumContractBytes = 64 * 1024;
    private const string Json = "application/json";

    /// <summary>
    /// What a caller is told when the host may have run a request and did not say so.
    /// </summary>
    internal const string Unconfirmed =
        "The host did not confirm the request, so it may have been carried out. Make the same call again to settle it, with the same update ID for " +
        "an assessment. Nothing is stored twice.";

    private const string Unavailable = "The connected Designer is unavailable. Check your connection and sign-in.";
    private const string Refused = "Access to the connected Designer was refused.";
    private const string Unreadable = "The connected Designer answered with data that local Epic cannot read.";
    private const string TooLarge = "The list or model is too large to read from the connected Designer.";

    /// <summary>
    /// What a caller is told when the host has no Designer API of version 1.
    /// </summary>
    internal const string NotOffered = "This host does not offer version 1 of the Designer API. Choose local storage to work on this PC.";

    /// <summary>
    /// What a caller is told when the host has the Designer API and keeps no evidence.
    /// </summary>
    internal const string EvidenceNotOffered =
        "This host does not keep implementation evidence and work-item links. Choose local storage to work on this PC.";

    /// <summary>
    /// What a caller is told when the host has the Designer API and does not list the workspaces it serves.
    /// </summary>
    internal const string CatalogNotOffered =
        "This host does not list its Designer workspaces. Name a workspace of the host by its ID, or update the host.";

    /// <summary>
    /// What a caller is told when the host speaks a newer version of the Designer API than this build reads.
    /// </summary>
    internal const string NewerContract =
        "The host speaks a newer version of the Designer API than this local Epic reads. Update local Epic.";

    private static readonly JsonSerializerOptions s_answers = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    // A member that is null is left out, so a member that a newer build adds does not reach a host that refuses it.
    private static readonly JsonSerializerOptions s_requests = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Reads one route of the host.
    /// </summary>
    /// <typeparam name="T">The record that the route answers.</typeparam>
    /// <param name="path">The path of the route.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The record.</returns>
    /// <exception cref="DesignerNotFoundException">The host has nothing at that address that it serves.</exception>
    /// <exception cref="DesignerValidationException">The host refused the read as invalid.</exception>
    /// <exception cref="DesignerConflictException">The host refused the read as a conflict.</exception>
    /// <exception cref="DesignerStorageException">The host could not be reached, refused the signed-in person, or failed.</exception>
    internal Task<T> ReadAsync<T>(string path, CancellationToken cancellationToken) where T : class =>
        ReadAsync<T>(path, [], Part.Models, cancellationToken);

    /// <summary>
    /// Reads one route that only a host with evidence has. It fails as <see cref="ReadAsync{T}(string, CancellationToken)"/>
    /// does, and as unavailable storage on a host that keeps no evidence.
    /// </summary>
    /// <typeparam name="T">The record that the route answers.</typeparam>
    /// <param name="path">The path of the route.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The record.</returns>
    internal Task<T> ReadEvidenceAsync<T>(string path, CancellationToken cancellationToken) where T : class =>
        ReadEvidenceAsync<T>(path, [], cancellationToken);

    /// <summary>
    /// Reads one route that only a host with evidence has, with query values.
    /// </summary>
    /// <typeparam name="T">The record that the route answers.</typeparam>
    /// <param name="path">The path of the route.</param>
    /// <param name="query">The names and values of the query, as they are. The connection escapes them.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The record.</returns>
    internal Task<T> ReadEvidenceAsync<T>(string path, IReadOnlyList<KeyValuePair<string, string>> query, CancellationToken cancellationToken)
        where T : class => ReadAsync<T>(path, query, Part.Evidence, cancellationToken);

    /// <summary>
    /// Reads the workspaces that the host serves to the signed-in person. It fails as
    /// <see cref="ReadAsync{T}(string, CancellationToken)"/> does, and as unavailable storage on a host that does not list them.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The workspaces, each with an ID, a code and a name, and no ID twice.</returns>
    /// <exception cref="DesignerStorageException">
    /// The host could not be reached, refused the signed-in person, does not list its workspaces, or answered a list
    /// that local Epic cannot read.
    /// </exception>
    internal async Task<DesignerWorkspaceCatalog> ReadCatalogAsync(CancellationToken cancellationToken)
    {
        DesignerWorkspaceCatalog catalog =
            await ReadAsync<DesignerWorkspaceCatalog>(DesignerHostPaths.Catalog, [], Part.Catalog, cancellationToken).ConfigureAwait(false);
        // A list that names a workspace twice, or without an ID or a name, would let a person choose something that no read finds.
        return catalog.Workspaces is { } workspaces
            && workspaces.All(workspace => workspace is { Code: not null } && workspace.Id != Guid.Empty && !string.IsNullOrWhiteSpace(workspace.Name))
            && workspaces.DistinctBy(workspace => workspace.Id).Count() == workspaces.Length
                ? catalog
                : throw new DesignerStorageException(Unreadable, outcomeUnknown: false);
    }

    private async Task<T> ReadAsync<T>(string path, IReadOnlyList<KeyValuePair<string, string>> query, Part part, CancellationToken cancellationToken)
        where T : class
    {
        HostAnswer answer;
        try
        {
            answer = await connection.ReadAsync(path, query, Json, MaximumBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (HostSignInRequiredException error)
        {
            throw new DesignerStorageException(error.Message, outcomeUnknown: false, error);
        }
        catch (HostUnavailableException error)
        {
            throw new DesignerStorageException(error.Reason == HostUnavailableReason.AnswerTooLarge ? TooLarge : Unavailable, outcomeUnknown: false, error);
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
                throw new DesignerStorageException(Unreadable, outcomeUnknown: false, error);
            }
        }

        if (answer.Status == 404)
        {
            DesignerHostContract contract = await RequireContractAsync(cancellationToken).ConfigureAwait(false);
            throw part switch
            {
                Part.Evidence when !contract.Evidence => new DesignerStorageException(EvidenceNotOffered, outcomeUnknown: false),
                Part.Catalog when !contract.Catalog => new DesignerStorageException(CatalogNotOffered, outcomeUnknown: false),
                // The route has no workspace and no item that could be missing, so a host that states it has to serve it.
                Part.Catalog => Failed(answer.Status),
                _ => new DesignerNotFoundException("The workspace or the item is unavailable. Read the list again.")
            };
        }

        throw answer.Status switch
        {
            200 => new DesignerStorageException(Unreadable, outcomeUnknown: false),
            403 => new DesignerStorageException(Refused, outcomeUnknown: false),
            409 => new DesignerConflictException("The model on the host changed. Read it again."),
            400 or 413 or 415 or 422 => new DesignerValidationException("The host refused the read as invalid."),
            _ => Failed(answer.Status)
        };
    }

    /// <summary>
    /// Sends one typed request that the caller built, and answers the receipt as the host wrote it.
    /// </summary>
    /// <param name="envelope">The request, with the caller's request ID. The caller sends the same envelope again to repeat it.</param>
    /// <param name="cancellationToken">Cancels the request. A request that left may still be carried out.</param>
    /// <returns>
    /// The receipt of the host, for the request ID of the envelope, with every outcome: also a refusal, and also an
    /// outcome that this build does not know.
    /// </returns>
    /// <exception cref="DesignerValidationException">The host refused the body before it ran the request.</exception>
    /// <exception cref="DesignerStorageException">
    /// The host could not be reached, refused the signed-in person, failed, or answered something that is not the receipt
    /// of this request. <see cref="DesignerStorageException.OutcomeUnknown"/> tells whether the host may have run it.
    /// </exception>
    internal async Task<JsonElement> SendAsync(RequestEnvelope envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        HostAnswer answer;
        try
        {
            answer = await connection.WriteAsync(HttpMethod.Post, DesignerHostPaths.Requests, JsonSerializer.SerializeToUtf8Bytes(envelope, s_requests),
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

        if (answer.Status == 200 && IsJson(answer) && ReceiptOf(answer, envelope.RequestId) is { } receipt)
        {
            return receipt;
        }

        throw answer.Status switch
        {
            // The route of typed requests exists on every host of version 1, so nothing received the request.
            404 => new DesignerStorageException(NotOffered, outcomeUnknown: false),
            403 => new DesignerStorageException(Refused, outcomeUnknown: false),
            429 => new DesignerStorageException("The host is busy and did not take the request. Try again later.", outcomeUnknown: false),
            400 or 413 or 415 or 422 => new DesignerValidationException("The host refused the request as invalid. Check the values and send it again."),
            _ => new DesignerStorageException(Unconfirmed, outcomeUnknown: true)
        };
    }

    // A 404 is a thing that does not exist on a host that states version 1, and a missing API on a host that does not.
    private async Task<DesignerHostContract> RequireContractAsync(CancellationToken cancellationToken)
    {
        HostAnswer answer;
        try
        {
            answer = await connection.ReadAsync(DesignerHostPaths.Contract, Json, MaximumContractBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (HostSignInRequiredException error)
        {
            throw new DesignerStorageException(error.Message, outcomeUnknown: false, error);
        }
        catch (HostUnavailableException error)
        {
            throw new DesignerStorageException(Unavailable, outcomeUnknown: false, error);
        }

        DesignerHostContract? contract = null;
        if (answer.Status == 200 && IsJson(answer))
        {
            try
            {
                contract = JsonSerializer.Deserialize<DesignerHostContract>(answer.Body.Span, s_answers);
            }
            catch (JsonException error)
            {
                throw new DesignerStorageException(Unreadable, outcomeUnknown: false, error);
            }
        }

        if (answer.Status == 200 && contract?.Version == 1)
        {
            return contract;
        }

        // A raise of the version means that something of version 1 was removed or renamed, so this build cannot read it.
        throw (answer.Status, contract?.Version) switch
        {
            (200, > 1) => new DesignerStorageException(NewerContract, outcomeUnknown: false),
            (200, _) => new DesignerStorageException(Unreadable, outcomeUnknown: false),
            (404, _) => new DesignerStorageException(NotOffered, outcomeUnknown: false),
            (403, _) => new DesignerStorageException(Refused, outcomeUnknown: false),
            _ => Failed(answer.Status)
        };
    }

    private static JsonElement? ReceiptOf(HostAnswer answer, Guid requestId)
    {
        try
        {
            using var document = JsonDocument.Parse(answer.Body);
            JsonElement receipt = document.RootElement;
            // An answer for another request says nothing about this one.
            return receipt.ValueKind == JsonValueKind.Object
                && receipt.TryGetProperty(RequestEnvelope.Names.RequestId, out JsonElement id)
                && id.ValueKind == JsonValueKind.String && id.TryGetGuid(out Guid answered) && answered == requestId
                    ? receipt.Clone()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static DesignerStorageException Failed(int status) =>
        new($"The connected Designer answered with status {status}. Try again later.", outcomeUnknown: false);

    private static bool IsJson(HostAnswer answer) => string.Equals(answer.MediaType, Json, StringComparison.OrdinalIgnoreCase);

    // What a route belongs to, which decides what a 404 of a host of version 1 means.
    private enum Part
    {
        // The models, which every host of version 1 serves.
        Models,

        // The evidence and the work-item links, which a host serves when its contract states them.
        Evidence,

        // The list of workspaces, which a host serves when its contract states it.
        Catalog
    }
}
