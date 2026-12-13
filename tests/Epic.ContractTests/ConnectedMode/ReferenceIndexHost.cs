using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Index.Paging;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// A host in miniature: it serves the Index API over the Index operations it is given, the way section 4.2 of the
/// connected-mode design describes it. That design is <c>docs/local-mcp-technical-design.md</c> in the platform
/// repository. The reference host stands in for a real host in this repository's tests, and the fixtures under
/// <c>tests/Contracts/index-api</c> record what it exchanges.
/// </summary>
/// <remarks>
/// It classifies failures with the public policy of the Index module, as a real host over the same operations does,
/// so a failure has the same kind here, on a host and in standalone mode. It answers a document with the text that
/// <see cref="IIndexDocuments.ReadMarkdownAsync"/> gives, which has no byte order mark of the stored file any more, and
/// adds none.
/// </remarks>
internal sealed class ReferenceIndexHost(IIndexCatalogs catalogs, IIndexDocuments documents, string acceptedToken) : HttpMessageHandler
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
            ("GET", ["api", "index", "catalog"]) => await RecordAsync(writes: false, async () =>
            {
                IndexPageRequest page = Page(request.RequestUri);
                return IndexListPages.Cut(await catalogs.CatalogAsync(cancellationToken), page);
            }),
            ("GET", ["api", "index", var workspace, var key, "sources"]) => await RecordAsync(writes: false, async () =>
            {
                IndexPageRequest page = Page(request.RequestUri);
                return IndexListPages.Cut(await catalogs.SourcesAsync(Id(workspace), key, cancellationToken), page);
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
                await TextAsync(() => documents.ReadMarkdownAsync(Id(workspace), key, document, cancellationToken)),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        };
    }

    private async Task<HttpResponseMessage> RecordAsync<T>(bool writes, Func<Task<T>> operation) =>
        await s_invocation.InvokeAsync(_everyAction, [], writes, async () => await operation()) switch
        {
            ModuleResult<T>.Succeeded succeeded => Body(HttpStatusCode.OK, JsonSerializer.Serialize(succeeded.Value, ModuleContract.Json), Json),
            ModuleResult<T>.Failed failed => Failure(failed.Failure)
        };

    private async Task<HttpResponseMessage> TextAsync(Func<Task<string>> operation) =>
        await s_invocation.InvokeAsync(_everyAction, [], writes: false, async () => await operation()) switch
        {
            ModuleResult<string>.Succeeded succeeded => Body(HttpStatusCode.OK, succeeded.Value, "text/markdown; charset=utf-8"),
            ModuleResult<string>.Failed failed => Failure(failed.Failure)
        };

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
    private static IndexPageRequest Page(Uri address)
    {
        ILookup<string, string?> query = IndexApiExchange.Query(address);
        return IndexPageRequest.Read([.. query[IndexPageRequest.MaxBytesName]], [.. query[IndexPageRequest.AfterName]]);
    }

    private static Guid Id(string value) => Guid.TryParseExact(value, "D", out Guid id)
        ? id
        : throw new IndexRuleException("An ID in the address is not a GUID.");

    private static T Values<T>(string? body) => JsonSerializer.Deserialize<T>(body ?? "", ModuleContract.Json)
        ?? throw new IndexRuleException("Send the values of this operation as one JSON object.");

    private sealed record CreateIndexValues(string ShortKey, string Title, string? Description);

    private sealed record CreateFolderValues(string Name);

    private sealed record UploadValues(Guid FolderId, string FileName, string? ContentText, string? ContentBase64, string? Title, string? Description);
}
