namespace Epic.Index;

/// <summary>
/// Names the operations of the Index API, as a host states them in its <see cref="IndexContract"/>.
/// </summary>
public static class IndexContractOperations
{
    /// <summary>
    /// The version of the contract that this build speaks.
    /// </summary>
    public const int Version = 1;

    /// <summary>
    /// Lists the workspaces and indexes.
    /// </summary>
    public const string Catalog = "catalog";

    /// <summary>
    /// Lists the folders and documents of an index.
    /// </summary>
    public const string Sources = "sources";

    /// <summary>
    /// Creates an index.
    /// </summary>
    public const string CreateIndex = "createIndex";

    /// <summary>
    /// Creates a folder.
    /// </summary>
    public const string CreateFolder = "createFolder";

    /// <summary>
    /// Uploads a document under an upload ID.
    /// </summary>
    public const string Upload = "upload";

    /// <summary>
    /// Reads the Markdown text of a document.
    /// </summary>
    public const string ReadDocument = "readDocument";

    /// <summary>
    /// Lists the dossiers of an index.
    /// </summary>
    public const string ListDossiers = "listDossiers";

    /// <summary>
    /// Reads a dossier at its newest revision or at a named one.
    /// </summary>
    public const string ReadDossier = "readDossier";

    /// <summary>
    /// Reads a page of a dossier revision.
    /// </summary>
    public const string ReadDossierPage = "readDossierPage";

    /// <summary>
    /// Reads a source of a dossier revision.
    /// </summary>
    public const string ReadDossierSource = "readDossierSource";

    /// <summary>
    /// Reads the newest revision of a dossier as a draft.
    /// </summary>
    public const string ReadDossierDraft = "readDossierDraft";

    /// <summary>
    /// Reads the saved history of a dossier.
    /// </summary>
    public const string ReadDossierActivity = "readDossierActivity";

    /// <summary>
    /// Saves a dossier revision.
    /// </summary>
    public const string SaveDossier = "saveDossier";

    /// <summary>
    /// Uploads a source to a dossier.
    /// </summary>
    public const string UploadDossierSource = "uploadDossierSource";

    /// <summary>
    /// Admits a document under the ID a caller gives it.
    /// </summary>
    public const string AdmitDocument = "admitDocument";

    /// <summary>
    /// Reads the bytes of a document as they were uploaded.
    /// </summary>
    public const string ReadDocumentOriginal = "readDocumentOriginal";

    /// <summary>
    /// Issues a short-lived, read-only ticket with which the page of the Epic app reads the indexes of the signed-in
    /// person from the view surface of the host. A host that does not state it issues none, and that is no failure.
    /// </summary>
    public const string IssueViewTicket = "issueViewTicket";

    /// <summary>
    /// The six operations of the first slice, which a host without an answer of its own is taken to offer.
    /// </summary>
    public static IReadOnlyList<string> FirstSlice { get; } = [Catalog, Sources, CreateIndex, CreateFolder, Upload, ReadDocument];

    /// <summary>
    /// Every operation that this build knows.
    /// </summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Catalog, Sources, CreateIndex, CreateFolder, Upload, ReadDocument, ListDossiers, ReadDossier, ReadDossierPage, ReadDossierSource,
        ReadDossierDraft, ReadDossierActivity, SaveDossier, UploadDossierSource, AdmitDocument, ReadDocumentOriginal, IssueViewTicket
    ];
}
