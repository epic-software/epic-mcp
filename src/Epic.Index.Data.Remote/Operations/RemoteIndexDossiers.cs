using System.Globalization;
using Epic.Index.Data.Remote.Api;
using Epic.Index.Data.Remote.Refusals;
using Epic.Index.Domain;
using Epic.Index.Lists;

namespace Epic.Index.Data.Remote.Operations;

/// <summary>
/// Reads and saves dossiers on the host.
/// </summary>
/// <remarks>
/// <para>Not every host offers dossiers, so each operation first makes sure that this one states it. The host applies
/// every rule and decides what the signed-in person may do. Local Epic uses an answer only when it is about the dossier
/// that was asked for.</para>
/// <para>A save and an upload are sent with PUT under the revision ID of their caller, so sending one again cannot
/// store it twice. The text of a dossier and of its sources comes from the host and is third-party text.</para>
/// </remarks>
internal sealed class RemoteIndexDossiers(IndexApi api) : IIndexDossiers, IIndexDossierListProgress, IIndexOffer
{
    public Task RequireAsync(string operation, CancellationToken cancellationToken) => api.RequireAsync(operation, cancellationToken);

    /// <inheritdoc/>
    public Task<bool> HasRoomForAsync(AdmitDocumentCommand document, long size, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        return api.HasRoomForAsync(AdmitDocumentBody.Of(document), size, cancellationToken);
    }

    public Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        ListDossiersAsync(workspaceId, shortKey, null, cancellationToken);

    public async Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, IProgress<IndexListProgress>? progress,
        CancellationToken cancellationToken)
    {
        string path = IndexApiPaths.Dossiers(workspaceId, shortKey);
        await api.RequireAsync(IndexContractOperations.ListDossiers, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<IndexDossiersPage> pages = await api.ReadListAsync<IndexDossiersPage>(path, DossierAnswers.IsComplete,
            // An entry names its dossier and no index, so the answer cannot be held to the index that was asked.
            static _ => true,
            static page => new(page.Dossiers.Count, page.Next), progress, DossierRefusals.List, cancellationToken).ConfigureAwait(false);
        // A host gives the pages in the order of the IDs, which a new title does not change. The list is in the order of
        // the titles, as the one of this PC is.
        return [.. pages.SelectMany(static page => page.Dossiers).OrderBy(static dossier => dossier.Title, StringComparer.Ordinal)
            .ThenBy(static dossier => dossier.Id)];
    }

    public async Task<DossierEntry> SaveDossierAsync(Guid workspaceId, string shortKey, DossierDraft draft, CancellationToken cancellationToken)
    {
        IndexRuleException.RequireValue(draft);
        string path = IndexApiPaths.DossierRevision(workspaceId, shortKey, draft.DossierId, draft.RevisionId);
        await api.RequireAsync(IndexContractOperations.SaveDossier, cancellationToken).ConfigureAwait(false);
        return await api.PutAsync<DossierDraft, DossierEntry>(path, draft, IndexApiCall.Save, static _ => true,
            entry => entry.Id == draft.DossierId && entry.RevisionId == draft.RevisionId, DossierRefusals.Save, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DossierEntry> UploadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, string fileName, string? contentBase64, string? contentText, string? title, string? executiveSummary,
        CancellationToken cancellationToken)
    {
        string path = IndexApiPaths.DossierUpload(workspaceId, shortKey, dossierId, uploadRevisionId);
        await api.RequireAsync(IndexContractOperations.UploadDossierSource, cancellationToken).ConfigureAwait(false);
        return await api.PutAsync<DossierUploadBody, DossierEntry>(path,
            new(folderId, fileName, contentText, contentBase64, title, executiveSummary), IndexApiCall.Upload, static _ => true,
            entry => entry.Id == dossierId && entry.RevisionId == uploadRevisionId, DossierRefusals.Upload, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DossierRead> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId,
        CancellationToken cancellationToken)
    {
        string path = IndexApiPaths.Dossier(workspaceId, shortKey, dossierId);
        await api.RequireAsync(IndexContractOperations.ReadDossier, cancellationToken).ConfigureAwait(false);
        return await api.ReadRecordAsync<DossierRead>(path,
            revisionId is { } revision ? [new(IndexApiPaths.RevisionParameter, revision.ToString("D"))] : [],
            DossierAnswers.IsComplete,
            read => read.Dossier.Id == dossierId && (revisionId is null || read.Dossier.RevisionId == revisionId),
            DossierRefusals.Read, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DossierPageRead> ReadDossierPageAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, Guid pageId,
        CancellationToken cancellationToken)
    {
        string path = IndexApiPaths.DossierPage(workspaceId, shortKey, dossierId, revisionId, pageId);
        await api.RequireAsync(IndexContractOperations.ReadDossierPage, cancellationToken).ConfigureAwait(false);
        return await api.ReadRecordAsync<DossierPageRead>(path, [], DossierAnswers.IsComplete, page => page.Id == pageId,
            DossierRefusals.ReadPage, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> ReadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, string documentId,
        CancellationToken cancellationToken)
    {
        string path = IndexApiPaths.DossierSource(workspaceId, shortKey, dossierId, revisionId, documentId);
        await api.RequireAsync(IndexContractOperations.ReadDossierSource, cancellationToken).ConfigureAwait(false);
        return await api.ReadTextAsync(path, cancellationToken, DossierRefusals.ReadSource).ConfigureAwait(false);
    }

    public async Task<DossierDraft> EditDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken)
    {
        string path = IndexApiPaths.DossierDraft(workspaceId, shortKey, dossierId);
        await api.RequireAsync(IndexContractOperations.ReadDossierDraft, cancellationToken).ConfigureAwait(false);
        return await api.ReadRecordAsync<DossierDraft>(path, [], DossierAnswers.IsComplete,
            draft => draft.DossierId == dossierId && IsOfItsHead(draft), DossierRefusals.ReadDraft, cancellationToken).ConfigureAwait(false);
    }

    // A draft names the revision that it was read at twice: as its own, and as the one that a save of it follows. An
    // editor keeps the second one. Without it, or with another one, the next save is refused as a conflict with a
    // change that nobody made.
    private static bool IsOfItsHead(DossierDraft draft) => draft.RevisionId != Guid.Empty && draft.ExpectedRevisionId == draft.RevisionId;

    public async Task<DossierActivityResult> ReadDossierActivityAsync(Guid workspaceId, string shortKey, Guid dossierId, int? beforeSequence,
        CancellationToken cancellationToken)
    {
        string path = IndexApiPaths.DossierActivity(workspaceId, shortKey, dossierId);
        await api.RequireAsync(IndexContractOperations.ReadDossierActivity, cancellationToken).ConfigureAwait(false);
        return await api.ReadRecordAsync<DossierActivityResult>(path,
            beforeSequence is { } before ? [new(IndexApiPaths.BeforeParameter, before.ToString(CultureInfo.InvariantCulture))] : [],
            DossierAnswers.IsComplete, activity => GoesBackFrom(activity, beforeSequence), DossierRefusals.ReadActivity, cancellationToken)
            .ConfigureAwait(false);
    }

    // A history carries no dossier ID. What it can be held to is its size and its order: the newest revision first, each
    // older than the one before it and all older than the place that was asked for, and a continuation from the oldest
    // of them. A continuation that does not move on would be followed without end, and one further back skips revisions.
    // A dossier that is there was saved, so its history asked for from the start is never empty.
    private static bool GoesBackFrom(DossierActivityResult activity, int? beforeSequence)
    {
        if (activity.Revisions.Length > DossierActivityResult.MaximumRevisions || (beforeSequence is null && activity.Revisions.Length == 0))
        {
            return false;
        }

        long bound = beforeSequence ?? long.MaxValue;
        foreach (DossierActivityEntry revision in activity.Revisions)
        {
            if (revision.Sequence < 1 || revision.Sequence >= bound)
            {
                return false;
            }

            bound = revision.Sequence;
        }

        return activity.NextBeforeSequence is not { } next || (activity.Revisions.Length > 0 && next == bound);
    }
}
