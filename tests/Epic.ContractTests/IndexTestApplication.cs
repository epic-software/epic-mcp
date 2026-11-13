using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Mcp;
using Epic.Modules.Index;

namespace Epic.ContractTests;

internal sealed class IndexTestApplication(SqliteIndexStorageService store)
{
    internal IndexCatalogs Catalogs { get; } = new(store);
    internal IndexDocuments Documents { get; } = new(store);
    internal IndexSummaries Summaries { get; } = new(store, store);
    internal IndexDossiers Dossiers { get; } = new(store);

    internal IndexTools Tools(ICapabilityAuthorization authorization) =>
        new(Catalogs, Documents, Summaries, Dossiers, authorization);
}
