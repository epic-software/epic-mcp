using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Lists;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// A host in miniature: it serves the Index API over the Index operations it is given, the way section 4.2 of the
/// connected-mode design describes it. That design is <c>docs/local-mcp-technical-design.md</c> in the platform
/// repository. The reference host stands in for a real host in this repository's tests, and the fixtures under
/// <c>tests/Contracts/index-api</c> record what it exchanges.
/// </summary>
/// <remarks>
/// <para>It classifies failures with the public policy of the Index module, as a real host over the same operations does,
/// so a failure has the same kind here, on a host and in standalone mode. It answers a document with the text that
/// <see cref="IIndexDocuments.ReadMarkdownAsync"/> gives, which has no byte order mark of the stored file any more, and
/// adds none.</para>
/// <para>It plays three hosts, by <see cref="Offered"/>: one that states every operation it serves, one that states a
/// chosen few, and one from before the contract answer existed, which has no such answer.</para>
/// <para>A host may answer a list in pages in one of two ways, and this one plays either: it cuts each page from the
/// whole list that the Index operations give, in the order of that list, or it reads each page from its storage by key,
/// in the order of the keys of the storage. Who reads the pages sorts the joined list in both cases.</para>
/// </remarks>
/// <param name="catalogs">Lists and creates the indexes and folders of the host.</param>
/// <param name="documents">Keeps the documents of the host.</param>
/// <param name="acceptedToken">The access token that the host accepts.</param>
/// <param name="dossiers">Keeps the dossiers of the host. A host that states no operation on dossiers needs none.</param>
/// <param name="pages">
/// Reads the pages of the catalog, of the sources and of the dossiers from the storage of the host, by key. Without it,
/// the host cuts each page from the whole list that <paramref name="catalogs"/> or <paramref name="dossiers"/> gives.
/// </param>
internal sealed partial class ReferenceIndexHost(IIndexCatalogs catalogs, IIndexDocuments documents, string acceptedToken,
    IIndexDossiers? dossiers = null, IndexPagedLists? pages = null) : HttpMessageHandler
{
    private const string Json = "application/json; charset=utf-8";
    private static readonly ModuleInvocation s_invocation = new(IndexFailures.DeniedMessage, IndexFailures.Classify);
    private readonly CapabilityAuthorization _everyAction = new(null);

    /// <summary>
    /// Gets what was exchanged, in order.
    /// </summary>
    internal List<IndexApiExchange> Exchanges { get; } = [];

    /// <summary>
    /// Gets or sets whether the host is stopped: no connection to it can be made.
    /// </summary>
    internal bool Stopped { get; set; }

    /// <summary>
    /// Gets or sets the operations that the host states in its contract answer, by the names of
    /// <see cref="IndexContractOperations"/>, or <see langword="null"/> for a host without that answer.
    /// </summary>
    /// <remarks>
    /// An operation beyond the first slice that the host does not state has no address on it either: a request for it
    /// is answered as any unknown address is.
    /// </remarks>
    internal IReadOnlyList<string>? Offered { get; set; } = IndexContractOperations.FirstSlice;

    /// <summary>
    /// Gets or sets the largest body of a write that the host states in its contract answer, or <see langword="null"/> for a
    /// host that does not say.
    /// </summary>
    internal long? MaximumWriteBytes { get; set; }

    /// <summary>
    /// Gets or sets the largest page of a list that the host gives, in bytes, whatever a request asks for. A host may
    /// give a smaller page than was asked for.
    /// </summary>
    internal int LargestPageBytes { get; set; } = int.MaxValue;

    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Stopped)
        {
            throw new HttpRequestException(HttpRequestError.ConnectionError, "The host is stopped.");
        }

        string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        HttpResponseMessage response = await AnswerAsync(request, body, cancellationToken);
        Exchanges.Add(await IndexApiExchange.FromAsync(request, body, response, cancellationToken));
        return response;
    }

    private async Task<HttpResponseMessage> AnswerAsync(HttpRequestMessage request, string? body, CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization is not { Scheme: "Bearer" } authorization || authorization.Parameter != acceptedToken)
        {
            var refused = new HttpResponseMessage(HttpStatusCode.Unauthorized);
            refused.Headers.WwwAuthenticate.Add(new("Bearer",
                $"resource_metadata=\"{request.RequestUri!.GetLeftPart(UriPartial.Authority)}/.well-known/oauth-protected-resource\""));
            return refused;
        }

        string[] path = [.. request.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString)];
        return (request.Method.Method, path) switch
        {
            ("GET", ["api", "index", "contract"]) when Offered is { } offered =>
                await RecordAsync(writes: false, () => Task.FromResult(new IndexContract(IndexContractOperations.Version, offered, MaximumWriteBytes))),
            // Before the creation of an index, whose address has the same form. A host that does not state it has no such address.
            ("POST", ["api", "index", "view-tickets"]) when Offered?.Contains(IndexContractOperations.IssueViewTicket) == true =>
                await RecordAsync(writes: false, () => Task.FromResult(IssueViewTicket())),
            ("GET", ["api", "index", "catalog"]) => await RecordAsync(writes: false, async () =>
            {
                IndexPageRequest page = Page(request.RequestUri);
                return pages is not null
                    ? await pages.CatalogAsync(page, cancellationToken)
                    : IndexListPages.Cut(await catalogs.CatalogAsync(cancellationToken), page);
            }),
            ("GET", ["api", "index", var workspace, var key, "sources"]) => await RecordAsync(writes: false, async () =>
            {
                IndexPageRequest page = Page(request.RequestUri);
                return pages is not null
                    ? await pages.SourcesAsync(Id(workspace), key, page, cancellationToken)
                    : IndexListPages.Cut(await catalogs.SourcesAsync(Id(workspace), key, cancellationToken), page);
            }),
            ("POST", ["api", "index", var workspace]) => await RecordAsync(writes: true, () =>
            {
                CreateIndexValues values = Values<CreateIndexValues>(body);
                return catalogs.CreateIndexAsync(Id(workspace), values.ShortKey, values.Title, values.Description ?? "", cancellationToken);
            }),
            ("POST", ["api", "index", var workspace, var key, "folders"]) => await RecordAsync(writes: true, () =>
                catalogs.CreateFolderAsync(Id(workspace), key, Values<CreateFolderValues>(body).Name, cancellationToken)),
            ("PUT", ["api", "index", var workspace, var key, "uploads", var upload]) => await RecordAsync(writes: true, () =>
            {
                UploadValues values = Values<UploadValues>(body);
                return documents.UploadAsync(new(Id(upload), new(Id(workspace), key), values.FolderId, values.FileName, values.ContentBase64,
                    values.Title, values.Description, values.ContentText), cancellationToken);
            }),
            ("GET", ["api", "index", var workspace, var key, "documents", var document]) =>
                await TextAsync(request, () => documents.ReadMarkdownAsync(Id(workspace), key, document, cancellationToken)),
            _ => await BeyondTheFirstSliceAsync(request, path, body, cancellationToken)
        };
    }

    private async Task<HttpResponseMessage> RecordAsync<T>(bool writes, Func<Task<T>> operation) =>
        await s_invocation.InvokeAsync(_everyAction, [], writes, async () => await operation()) switch
        {
            ModuleResult<T>.Succeeded succeeded => Body(HttpStatusCode.OK, JsonSerializer.Serialize(succeeded.Value, ModuleContract.Json), Json),
            ModuleResult<T>.Failed failed => Failure(failed.Failure)
        };

    // The text is read before the tag is compared, so a caller who may not read it, or a text that is gone, is refused
    // as on any read. Use a distinct strong tag format so the shared fixture cannot depend on the platform host's tag.
    private async Task<HttpResponseMessage> TextAsync(HttpRequestMessage request, Func<Task<string>> operation)
    {
        ModuleResult<string> read = await s_invocation.InvokeAsync(_everyAction, [], writes: false, async () => await operation());
        if (read is not ModuleResult<string>.Succeeded succeeded)
        {
            return Failure(((ModuleResult<string>.Failed)read).Failure);
        }

        var tag = new EntityTagHeaderValue($"\"reference-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(succeeded.Value)))}\"");
        HttpResponseMessage response = request.Headers.IfNoneMatch.Any(held => !held.IsWeak && held.Tag == tag.Tag)
            ? new HttpResponseMessage(HttpStatusCode.NotModified)
            : Body(HttpStatusCode.OK, succeeded.Value, "text/markdown; charset=utf-8");
        response.Headers.ETag = tag;
        return response;
    }

    private static HttpResponseMessage Failure(ToolFailure failure) => Body(failure.Failure switch
    {
        ModuleFailure.Validation => HttpStatusCode.BadRequest,
        ModuleFailure.Forbidden => HttpStatusCode.Forbidden,
        ModuleFailure.NotFound => HttpStatusCode.NotFound,
        ModuleFailure.Conflict => HttpStatusCode.Conflict,
        ModuleFailure.Throttled => HttpStatusCode.TooManyRequests,
        ModuleFailure.OutcomeUnknown => HttpStatusCode.InternalServerError,
        _ => HttpStatusCode.ServiceUnavailable
    }, JsonSerializer.Serialize(failure, ModuleContract.Json), Json);

    private static HttpResponseMessage Body(HttpStatusCode status, string text, string contentType)
    {
        var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(text)) };
        response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return response;
    }

    // The size and the start of the page that a request for a list asks for, read before the list is.
    private IndexPageRequest Page(Uri address)
    {
        ILookup<string, string?> query = IndexApiExchange.Query(address);
        var asked = IndexPageRequest.Read([.. query[IndexPageRequest.MaxBytesName]], [.. query[IndexPageRequest.AfterName]]);
        return asked.MaxBytes <= LargestPageBytes
            ? asked
            : IndexPageRequest.Read([LargestPageBytes.ToString(CultureInfo.InvariantCulture)], [.. query[IndexPageRequest.AfterName]]);
    }

    // A ticket of 32 random bytes in base64url, valid for an hour from now to the second, as a host issues one.
    private static ViewTicketValues IssueViewTicket() =>
        new(Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32)), DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()));

    private static Guid Id(string value) => Guid.TryParseExact(value, "D", out Guid id)
        ? id
        : throw new IndexRuleException("An ID in the address is not a GUID.");

    private static T Values<T>(string? body) => JsonSerializer.Deserialize<T>(body ?? "", ModuleContract.Json)
        ?? throw new IndexRuleException("Send the values of this operation as one JSON object.");

    // A class and not a record, so that no generated text form names the ticket.
    private sealed class ViewTicketValues(string ticket, DateTimeOffset expiresAt)
    {
        public string Ticket { get; } = ticket;

        public DateTimeOffset ExpiresAt { get; } = expiresAt;
    }

    private sealed record CreateIndexValues(string ShortKey, string Title, string? Description);

    private sealed record CreateFolderValues(string Name);

    private sealed record UploadValues(Guid FolderId, string FileName, string? ContentText, string? ContentBase64, string? Title, string? Description);
}
