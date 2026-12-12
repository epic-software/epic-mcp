using Epic.Index.Domain;

namespace Epic.Index.Data.Remote.Refusals;

/// <summary>
/// Refuses every dossier operation in connected mode.
/// </summary>
internal sealed class RefusingDossierStore : IDossierStore
{
    public Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        ConnectedMode.Refuse<IReadOnlyList<DossierEntry>>();

    public DossierEntry SaveDossier(Guid workspaceId, string shortKey, DossierRevision revision, string requestHash,
        CancellationToken cancellationToken) => throw ConnectedMode.Refusal();

    public Task<DossierOutline> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId,
        CancellationToken cancellationToken) => ConnectedMode.Refuse<DossierOutline>();

    public Task<DossierActivitySnapshot[]> ReadDossierActivityAsync(Guid workspaceId, string shortKey, Guid dossierId, int? beforeSequence,
        int limit, CancellationToken cancellationToken) => ConnectedMode.Refuse<DossierActivitySnapshot[]>();

    public Task<(DossierPageSnapshot Page, DossierStatementDraft[] Statements)> ReadDossierPageAsync(Guid workspaceId, string shortKey,
        Guid dossierId, Guid revisionId, Guid pageId, CancellationToken cancellationToken) =>
        ConnectedMode.Refuse<(DossierPageSnapshot Page, DossierStatementDraft[] Statements)>();

    public Task<byte[]> ReadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, DocumentId documentId,
        CancellationToken cancellationToken) => ConnectedMode.Refuse<byte[]>();

    public UploadStoreResult<DossierEntry> UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, MarkdownDocument document, byte[] bytes, string? executiveSummary, CancellationToken cancellationToken) =>
        throw ConnectedMode.Refusal();

    public Task<DossierDraft> EditDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken) =>
        ConnectedMode.Refuse<DossierDraft>();
}
