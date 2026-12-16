using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Modules.Designer.Requests;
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
/// <see cref="DesignerToolPolicy"/>, so a failure reads as it does for every other Designer tool.
/// </para>
/// <para>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into the
/// input schema, where a model reads it.
/// </para>
/// </remarks>
/// <param name="definitions">The context definitions.</param>
/// <param name="processes">The scenarios and process flows.</param>
/// <param name="requirements">The shared requirements.</param>
/// <param name="installation">The kind of installation, which decides the actions a read demands.</param>
/// <param name="contracts">The contracts of the request types of <c>designer_change</c> in this installation.</param>
/// <param name="authorization">The permissions of the caller.</param>
/// <param name="traces">The requirement trace, or <see langword="null"/> when the installation has no provider ports.</param>
[McpServerToolType]
internal sealed partial class DesignerReadTools(IDesignerDefinitions definitions, IDesignerProcesses processes, IDesignerRequirements requirements,
    DesignerInstallation installation, DesignerChangeContracts contracts, ICapabilityAuthorization authorization, IDesignerTraces? traces = null)
{
    /// <summary>
    /// Names the tool that opens a workspace.
    /// </summary>
    internal const string CatalogName = "designer_catalog";

    /// <summary>
    /// Names the tool that reads what an address names.
    /// </summary>
    internal const string ReadName = "designer_read";

    private readonly DesignerReads _reads = new(definitions, processes, requirements, traces, contracts);

    /// <summary>
    /// Declares exactly the tools registered by this class.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
    [
        new("tool", CatalogName),
        new("tool", ReadName)
    ];

    /// <summary>
    /// Completes the definition of <see cref="Read"/>: its output schema declares the members every result has, and
    /// allows the others, because they depend on what the address names.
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
    }

    /// <summary>
    /// Opens a workspace: its address, its domains with the addresses of their lists, and the address of its requirements.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The catalogue of the workspace, or an error result.</returns>
    [McpServerTool(Name = CatalogName, Title = "Open a Designer workspace", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DesignerCatalogResult))]
    [Description("Opens one Designer workspace: the context definitions (domains) with their names and versions, and the addresses that read each domain, its scenarios, its flows and the shared requirements. Read those addresses with designer_read.")]
    public partial Task<CallToolResult> Catalog(Guid workspaceId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, installation.Demands(writes: false), () => _reads.CatalogAsync(workspaceId, cancellationToken));

    /// <summary>
    /// Reads what one address names: a workspace, a list in pages, or one item.
    /// </summary>
    /// <param name="address">An address from the result of designer_catalog or of an earlier designer_read, such as epic://designer/{workspaceId}/domains, or a contract address of designer_change.</param>
    /// <param name="cursor">Only for the address of a list: the next of the previous page, to read the page that follows. Omit it to read the first page.</param>
    /// <param name="limit">Only for the address of a list: the most items a page holds, from 1 to 200. The default is 50.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>What the address names, with its address and, for a list, the cursor of the next page; or an error result.</returns>
    [McpServerTool(Name = ReadName, Title = "Read Designer by address", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(DesignerReadResult))]
    [Description("Reads what one Designer address names: a workspace, a domain with its concepts, fields and relationships, a scenario, a flow with its steps, a requirement with the steps that use it, or a list of them. Take every address from the result of designer_catalog or of an earlier read, and never build one. Every item in a result has its own address and version. A list comes in pages: when next is present, call again with the same address and cursor set to next. It also reads the contracts of designer_change: epic://contracts/designer lists the request types, and epic://contracts/{type}/{version} is one contract. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> Read(string address, string? cursor = null,
        [Range(1, DesignerPage.MaxLimit)] int limit = Epic.Modules.Designer.Reading.DesignerPage.DefaultLimit, CancellationToken cancellationToken = default) =>
        DesignerToolPolicy.RunAsync(authorization, installation.Demands(writes: false), () => _reads.ReadAsync(address, cursor, limit, cancellationToken));
}
