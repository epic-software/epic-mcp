namespace Epic.Index;

/// <summary>
/// The Index operations over the data of one storage.
/// </summary>
/// <remarks>
/// A composition builds one for each storage that the installation offers, so a caller that serves more than one
/// storage picks the whole set at once and cannot mix the catalog of one with the documents of another.
/// </remarks>
/// <param name="Catalogs">Lists and creates indexes and folders.</param>
/// <param name="Documents">Uploads and reads documents.</param>
/// <param name="Dossiers">Reads and saves dossiers.</param>
/// <param name="Offer">
/// The operations and limits of the whole storage. Without one the storage accepts every operation and document size.
/// </param>
public sealed record IndexOperations(IIndexCatalogs Catalogs, IIndexDocuments Documents, IIndexDossiers Dossiers, IIndexOffer? Offer);
