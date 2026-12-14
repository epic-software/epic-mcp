using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Lists;
using Epic.Mcp;

namespace Epic.ContractTests.ConnectedMode;

// The operations beyond the first slice: the dossiers, a document under its own ID and the original bytes. Each has an
// address only while the host states it.
internal sealed partial class ReferenceIndexHost
{
    private IIndexDossiers Dossiers => dossiers ?? throw new InvalidOperationException("This host states operations on dossiers and was given none.");

    private bool Offers(string operation) => Offered?.Contains(operation) == true;

    private async Task<HttpResponseMessage> BeyondTheFirstSliceAsync(HttpRequestMessage request, string[] path, string? body,
        CancellationToken cancellationToken) => (request.Method.Method, path) switch
        {
            ("GET", ["api", "index", var workspace, var key, "documents", var document, "original"])
                when Offers(IndexContractOperations.ReadDocumentOriginal) =>
                await BytesAsync(() => documents.ReadOriginalAsync(Id(workspace), key, document, cancellationToken)),
            ("PUT", ["api", "index", var workspace, var key, "documents", var document]) when Offers(IndexContractOperations.AdmitDocument) =>
                await RecordAsync(writes: true, () =>
                {
                    AdmitDocumentValues values = Values<AdmitDocumentValues>(body);
                    return documents.AdmitDocumentAsync(new(new(Id(workspace), key), document, values.Folder, values.FileName, values.Title,
                        values.Description, values.ContentBase64), cancellationToken);
                }),
            ("GET", ["api", "index", var workspace, var key, "dossiers"]) when Offers(IndexContractOperations.ListDossiers) =>
                await RecordAsync(writes: false, async () =>
                {
                    IndexPageRequest page = Page(request.RequestUri!);
                    return pages is not null
                        ? await pages.DossiersAsync(Id(workspace), key, page, cancellationToken)
                        : IndexListPages.Cut(await Dossiers.ListDossiersAsync(Id(workspace), key, cancellationToken), page);
                }),
            ("GET", ["api", "index", var workspace, var key, "dossiers", var dossier]) when Offers(IndexContractOperations.ReadDossier) =>
                await RecordAsync(writes: false, () => Dossiers.ReadDossierAsync(Id(workspace), key, Id(dossier),
                    Optional(request.RequestUri!, "revision") is { } revision ? Id(revision) : null, cancellationToken)),
            ("GET", ["api", "index", var workspace, var key, "dossiers", var dossier, "revisions", var revision, "pages", var page])
                when Offers(IndexContractOperations.ReadDossierPage) =>
                await RecordAsync(writes: false, () =>
                    Dossiers.ReadDossierPageAsync(Id(workspace), key, Id(dossier), Id(revision), Id(page), cancellationToken)),
            ("GET", ["api", "index", var workspace, var key, "dossiers", var dossier, "revisions", var revision, "sources", var document])
                when Offers(IndexContractOperations.ReadDossierSource) =>
                await TextAsync(request, () =>
                    Dossiers.ReadDossierSourceAsync(Id(workspace), key, Id(dossier), Id(revision), document, cancellationToken)),
            ("GET", ["api", "index", var workspace, var key, "dossiers", var dossier, "draft"]) when Offers(IndexContractOperations.ReadDossierDraft) =>
                await RecordAsync(writes: false, () => Dossiers.EditDossierAsync(Id(workspace), key, Id(dossier), cancellationToken)),
            ("GET", ["api", "index", var workspace, var key, "dossiers", var dossier, "activity"])
                when Offers(IndexContractOperations.ReadDossierActivity) =>
                await RecordAsync(writes: false, () => Dossiers.ReadDossierActivityAsync(Id(workspace), key, Id(dossier),
                    Optional(request.RequestUri!, "before") is { } before ? Sequence(before) : null, cancellationToken)),
            ("PUT", ["api", "index", var workspace, var key, "dossiers", var dossier, "revisions", var revision])
                when Offers(IndexContractOperations.SaveDossier) =>
                await RecordAsync(writes: true, () =>
                {
                    DossierDraft draft = Values<DossierDraft>(body);
                    return draft.DossierId == Id(dossier) && draft.RevisionId == Id(revision)
                        ? Dossiers.SaveDossierAsync(Id(workspace), key, draft, cancellationToken)
                        : throw new IndexRuleException("The dossier ID and the revision ID of the address must be those of the draft.");
                }),
            ("PUT", ["api", "index", var workspace, var key, "dossiers", var dossier, "uploads", var revision])
                when Offers(IndexContractOperations.UploadDossierSource) =>
                await RecordAsync(writes: true, () =>
                {
                    DossierUploadValues values = Values<DossierUploadValues>(body);
                    return Dossiers.UploadDossierSourceAsync(Id(workspace), key, Id(dossier), Id(revision), values.FolderId, values.FileName,
                        values.ContentBase64, values.ContentText, values.Title, values.ExecutiveSummary, cancellationToken);
                }),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        };

    // The bytes as they were uploaded. The text of a document leaves out a byte order mark, so a copy is made from these.
    private async Task<HttpResponseMessage> BytesAsync(Func<Task<byte[]>> operation)
    {
        ModuleResult<byte[]> read = await s_invocation.InvokeAsync(_everyAction, [], writes: false, async () => await operation());
        if (read is not ModuleResult<byte[]>.Succeeded succeeded)
        {
            return Failure(((ModuleResult<byte[]>.Failed)read).Failure);
        }

        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(succeeded.Value) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return response;
    }

    private static string? Optional(Uri address, string name) => IndexApiExchange.Query(address)[name].ToArray() switch
    {
        [] => null,
        [{ Length: > 0 } value] => value,
        _ => throw new IndexRuleException($"Send {name} once, or leave it out.", name)
    };

    private static int Sequence(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int sequence)
        ? sequence
        : throw new IndexRuleException("Send before once, as a whole number in digits only.", "before");

    private sealed record AdmitDocumentValues(string Folder, string FileName, string? Title, string? Description, string ContentBase64);

    private sealed record DossierUploadValues(Guid? FolderId, string FileName, string? ContentText, string? ContentBase64, string? Title,
        string? ExecutiveSummary);
}
