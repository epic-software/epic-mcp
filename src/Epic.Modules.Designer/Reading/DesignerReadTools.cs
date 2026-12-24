using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Designer.Contracts;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer.Reading;

/// <summary>
/// Offers a model two tools that read all of Designer by address: one that opens a workspace, and one that reads
/// what an address names.
/// </summary>
/// <remarks>
/// <para>
/// A model starts at <see cref="Catalog"/> and follows the addresses in each result with <see cref="Read"/>. It never
/// builds an address, so the reads stay correct when the forms of the addresses change. <see cref="DesignerReads"/>
/// dispatches an address to exactly one service read and answers in the shape of the earlier tool for the same data.
/// </para>
/// <para>
/// Both tools demand the read actions that <see cref="DesignerInstallation"/> names for the installation, through
/// <see cref="DesignerToolPolicy"/>, so a failure reads as it does for every other Designer tool. A failure of the
/// host, such as a host that cannot be reached, a sign-in that is required or a host without the Designer API, is a
/// storage failure there, as it is for the read tools of Index and Backlog.
/// </para>
/// <para>
/// Both tools take the storage to read, as the read tools of Index and Backlog do, and ask <see cref="DesignerStorages"/>
/// for its reads inside the envelope, so a storage that the installation does not have is refused as invalid input.
/// The result names the storage that answered, through <see cref="DesignerStorageNamedResult"/>.
/// </para>
/// <para>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into the
/// input schema, where a model reads it.
/// </para>
/// </remarks>
/// <param name="storages">The reads of each storage of the installation.</param>
/// <param name="installation">The kind of installation, which decides the actions a read demands.</param>
/// <param name="authorization">The permissions of the caller.</param>
[McpServerToolType]
internal sealed partial class DesignerReadTools(DesignerStorages storages, DesignerInstallation installation, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Names the tool that opens a workspace.
    /// </summary>
    internal const string CatalogName = "designer_catalog";

    /// <summary>
    /// Names the tool that reads what an address names.
    /// </summary>
    internal const string ReadName = "designer_read";

    /// <summary>
    /// Declares exactly the tools registered by this class.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
    [
        new("tool", CatalogName),
        new("tool", ReadName)
    ];

    /// <summary>
    /// Completes the definition of <see cref="Catalog"/>: its output schema declares the storage that answered.
    /// </summary>
    /// <param name="tool">The protocol definition of <see cref="Catalog"/>, as the SDK generated it.</param>
    /// <exception cref="InvalidOperationException">The generated output schema is no object with properties.</exception>
    internal static void DeclareCatalog(Tool tool) => DesignerStorageNamedResult.Declare(tool);

    /// <summary>
    /// Completes the definition of <see cref="Read"/>: its output schema declares the members every result has, the
    /// storage that answered among them, and allows the others, because they depend on what the address names.
    /// </summary>
    /// <param name="tool">The protocol definition of <see cref="Read"/>, as the SDK generated it.</param>
    /// <exception cref="InvalidOperationException">The generated output schema is no object.</exception>
    internal static void Declare(Tool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (tool.OutputSchema is not { } output || JsonObject.Create(output) is not { } schema)
        {
            throw new InvalidOperationException($"Designer tool '{tool.Name}' must declare an object output schema.");
        }

        schema["additionalProperties"] = true;
        tool.OutputSchema = JsonSerializer.SerializeToElement(schema);
        DesignerStorageNamedResult.Declare(tool);
    }

    /// <summary>
    /// Opens a workspace: its address, its domains with the addresses of their lists, and the address of its requirements.
    /// </summary>
    /// <param name="workspaceId">ID of a workspace of the storage read, from a workspace catalogue of this installation. On a PC connected to a host, a workspace of the host is one that a catalogue lists for storage connected. Never invent one.</param>
    /// <param name="storage">The storage that keeps the models. Omit it to read this PC.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The catalogue of the workspace with the storage that answered, or an error result.</returns>
    [McpServerTool(Name = CatalogName, Title = "Open a Designer workspace", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DesignerCatalogResult))]
    [Description("Opens one Designer workspace: the context definitions (domains) with their names and versions, and the addresses that read each domain, its scenarios, its flows and the shared requirements. Read those addresses with designer_read. The result names the storage it came from.")]
    public partial Task<CallToolResult> Catalog(Guid workspaceId, [Description(DesignerStorages.ArgumentDescription)] DesignerStorage? storage = null,
        CancellationToken cancellationToken = default) =>
        ReadAsync(storage, reads => reads.CatalogAsync(workspaceId, cancellationToken));

    /// <summary>
    /// Reads what one address names: a workspace, a list in pages, or one item.
    /// </summary>
    /// <param name="address">An address from the result of designer_catalog or of an earlier designer_read, such as epic://designer/{workspaceId}/domains, or a contract address of designer_change.</param>
    /// <param name="cursor">Only for the address of a list: the next of the previous page, to read the page that follows. Omit it to read the first page.</param>
    /// <param name="limit">Only for the address of a list: the most items a page holds, from 1 to 200. The default is 50.</param>
    /// <param name="storage">The storage that keeps the models. Omit it to read this PC.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>What the address names, with its address, the storage that answered and, for a list, the cursor of the next page; or an error result.</returns>
    [McpServerTool(Name = ReadName, Title = "Read Designer by address", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DesignerReadResult))]
    [Description("Reads what one Designer address names: a workspace, a domain with its concepts, fields and relationships, a scenario, a flow with its steps, a step, a requirement with its wording, or a list of them. Take every address from the result of designer_catalog or of an earlier read, and never build one. Pass the storage of the result that gave the address; the result names the storage it came from. Every item in a result has its own address and version. A list comes in pages: when next is present, call again with the same address and cursor set to next. Each page is cut from the list as it is at that call, so after a change read the list again from the start. It also reads the contracts of designer_change: epic://contracts/designer lists the request types, and epic://contracts/{type}/{version} is one contract. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> Read(string address, string? cursor = null,
        [Range(1, DesignerPage.MaxLimit)] int limit = Epic.Modules.Designer.Reading.DesignerPage.DefaultLimit,
        [Description(DesignerStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        ReadAsync(storage, reads => reads.ReadAsync(address, cursor, limit, cancellationToken), Epic.Requests.ContractAddress.IsContractAddress(address));

    // The storage is named inside the envelope, after the permission, so a storage that the installation does not have
    // is refused as invalid input, as Index and Backlog refuse it. A contract is one of the request types of this
    // installation, which designer_change sends on this PC, so its result names the local storage whatever was asked.
    private Task<CallToolResult> ReadAsync<T>(DesignerStorage? storage, Func<DesignerReads, Task<T>> read, bool contract = false) =>
        DesignerToolPolicy.RunResultAsync(authorization, installation.Demands(writes: false), async () =>
        {
            DesignerStorage named = storages.OfRead(storage);
            DesignerStorage answered = contract ? DesignerStorage.Local : named;
            using IDisposable? scope = storages.Begin(answered);
            return DesignerStorageNamedResult.Ok(await read(storages.For(answered)).ConfigureAwait(false), answered);
        });
}
