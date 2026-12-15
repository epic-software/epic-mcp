using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Mcp;
using Epic.Mcp.Launch;
using Epic.Modules.Index.Results;
using ModelContextProtocol.Protocol;

namespace Epic.Modules.Index.Launch;

/// <summary>
/// Answers what the dashboard of the Index view reads when it opens.
/// </summary>
/// <remarks>
/// <para>
/// The dashboard reads the catalog of the storage it shows and then the dossier list of each index of the workspace
/// it shows. A connected installation has a dashboard for the indexes of the host and one for the indexes on this
/// PC, and each of their calls names its storage. A standalone installation has one dashboard, whose calls name
/// none. The answers carry the arguments in exactly that form, because the view finds an answer by them.
/// </para>
/// <para>
/// The dashboard shows the workspace that the launch selected when the catalog of the storage has it, and the first
/// workspace of that catalog otherwise. In some launches the dashboard of this PC shows no workspace; the lists of
/// the first workspace are then answered and not used.
/// </para>
/// <para>
/// Each answer comes from the tool the view would call, so the permissions, the notice for third-party text and the
/// failures are those of the tool. At most 12 dossier lists are read for one storage, since each list of a host is a
/// request to the host and the launch waits for them. A storage that says it offers no dossiers is asked for no
/// further list, as the view asks none after that refusal. After any other failure the next list is read.
/// </para>
/// </remarks>
/// <param name="storages">The Index operations of each storage of the installation.</param>
/// <param name="authorization">Decides what the caller may read, as it does for the tools.</param>
/// <param name="reads">The document and dossier reads that the tools share.</param>
internal sealed class IndexLaunchAnswers(IndexStorages storages, ICapabilityAuthorization authorization, IndexReads reads) : IAppLaunchAnswers
{
    private const int MaximumDossierLists = 12;

    /// <inheritdoc/>
    public string View => IndexModule.ModuleId;

    /// <inheritdoc/>
    public async IAsyncEnumerable<AppLaunchAnswer> ReadAsync(Guid? workspaceId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var tools = new IndexTools(storages, authorization, reads);
        // The dashboard that opens first is the one of the host, so its answers come first.
        IndexStorage?[] shown = storages.Connected ? [IndexStorage.Connected, IndexStorage.Local] : [null];
        foreach (IndexStorage? storage in shown)
        {
            CallToolResult catalog = await tools.Catalog(UnreportedProgress.Instance, storage, cancellationToken);
            // A read that was cancelled can end as a failure of its storage, which is no answer to give.
            cancellationToken.ThrowIfCancellationRequested();
            yield return new(IndexTools.CatalogName, Named(new JsonObject(), storage), catalog);
            foreach (IndexEntry index in ShownIndexes(catalog, workspaceId))
            {
                CallToolResult dossiers = await tools.ListDossiers(index.WorkspaceId, index.ShortKey, UnreportedProgress.Instance, storage, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                JsonObject arguments = new() { ["workspaceId"] = JsonSerializer.SerializeToNode(index.WorkspaceId, ModuleContract.Json), ["shortKey"] = index.ShortKey };
                yield return new(IndexTools.DossierListName, Named(arguments, storage), dossiers);
                if (OffersNoDossiers(dossiers))
                {
                    break;
                }
            }
        }
    }

    // A call of a connected installation names its storage after its other arguments. A standalone one names none.
    private static JsonObject Named(JsonObject arguments, IndexStorage? storage)
    {
        if (storage is { } named)
        {
            arguments.Add(StorageNamedResult.Member, JsonSerializer.SerializeToNode(named, ModuleContract.Json));
        }

        return arguments;
    }

    // The catalog is read once, as the view reads it, and the indexes are taken from the result the view gets.
    private static IEnumerable<IndexEntry> ShownIndexes(CallToolResult catalog, Guid? workspaceId)
    {
        if (catalog.IsError == true || catalog.StructuredContent is not { } content
            || content.Deserialize<IndexCatalogResult>(ModuleContract.Json) is not { } listed)
        {
            return [];
        }

        Guid? first = listed.Workspaces.Count > 0 ? listed.Workspaces[0].Id : null;
        Guid? shown = listed.Workspaces.Any(workspace => workspace.Id == workspaceId) ? workspaceId : first;
        return listed.Indexes.Where(index => index.WorkspaceId == shown).Take(MaximumDossierLists);
    }

    // The refusal that the view stops asking after: the storage does not offer the operation.
    private static bool OffersNoDossiers(CallToolResult dossiers) => dossiers.IsError == true
        && dossiers.Meta?[ToolResults.FailureKey] is JsonObject failure
        && failure["member"]?.GetValue<string>() == IIndexOffer.RefusedMember;
}
