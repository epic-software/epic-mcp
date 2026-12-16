using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Designer.Requests;
using Epic.Mcp;
using Epic.Mcp.TypedRequests;
using Epic.Modules.Designer.Reading;
using Epic.Requests;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer.Requests;

/// <summary>
/// Offers typed requests of Designer to a model: one tool that takes a request.
/// </summary>
/// <remarks>
/// <para>
/// The tool returns text only: no structured content and no output schema, as <c>index_change</c> does. The contracts
/// of its request types are read with <c>designer_read</c>.
/// </para>
/// <para>
/// <see cref="Change"/> is thin. It hands the arguments to the pipeline as an envelope and writes the receipt as
/// text. The pipeline finds the request type, demands the actions the type declares, checks the request against its
/// contract and runs it. A refusal comes back as an error result whose text is the receipt and whose metadata carries
/// the failure.
/// </para>
/// <para>
/// The schema lists the names of the request types that the kind of installation offers, and the registry answers
/// for every name, so a type that the kind does not offer gets the same receipt as a name no kind knows.
/// </para>
/// <para>
/// The tool takes no storage. It runs on the services without a key, which are those of the database of the
/// installation, so on a PC that is connected to a host it writes on this PC, as <c>index_change</c> does, and nothing
/// reaches the host.
/// </para>
/// <para>
/// The class and its tool method are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text of the
/// method into the input schema, where a model reads it. <see cref="Declare"/> completes what the registry decides.
/// </para>
/// </remarks>
/// <param name="pipeline">The pipeline of the installation, the one instance the module registers, which a host's API also resolves.</param>
/// <param name="operations">The application operations that a request runs on, in the storage of the installation.</param>
/// <param name="authorization">The permissions and the budget of the caller.</param>
internal sealed partial class DesignerRequestTools(RequestPipeline<DesignerRequestOperations> pipeline, DesignerRequestOperations operations,
    ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Names the tool that takes a typed request.
    /// </summary>
    internal const string ChangeName = "designer_change";

    // The tool is the door. A model calls it, and the door names nobody, as index_change does.
    private static readonly RequestOrigin s_origin = new(RequestDoor.ModelTool);

    /// <summary>
    /// Takes one typed request and answers with its receipt.
    /// </summary>
    /// <param name="type">Name of the request type.</param>
    /// <param name="version">Version of the contract you read.</param>
    /// <param name="requestId">New GUID for this request. Reuse it only to repeat the identical request.</param>
    /// <param name="target">Address the request acts on, from designer_catalog, designer_read or an earlier receipt.</param>
    /// <param name="input">The fields of the request type, as its contract gives them.</param>
    /// <param name="preconditions">What must hold, such as expectedVersion. The contract names them.</param>
    /// <param name="cancellationToken">Cancels the request before it commits.</param>
    /// <returns>The receipt as one block of JSON text: what the request made, or why it was refused and what that settled.</returns>
    [McpServerTool(Name = ChangeName, Title = "Change Designer", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Changes Designer models with one typed request.")]
    public async partial ValueTask<CallToolResult> Change([ResolvedByTool] string type, int version, Guid requestId, string target,
        JsonElement input, JsonElement? preconditions = null, CancellationToken cancellationToken = default) =>
        ToolResults.Receipt(await pipeline.RunAsync(new(type, version, requestId, target, preconditions, input), s_origin, authorization,
            operations, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Completes the definition of <see cref="Change"/> with what the registry of the installation decides.
    /// </summary>
    /// <remarks>
    /// The description names the request types in plain words, because a client that searches tools reads names and
    /// descriptions. It names no version: the list of request types says which versions the installation serves. On a
    /// PC that is connected to a host it says, in the words of <c>index_change</c>, that the change is made on this PC
    /// and that nothing reaches the host, so a model does not take a change for a change of the host.
    /// </remarks>
    /// <param name="tool">The protocol definition of <see cref="Change"/>, as the SDK generated it.</param>
    /// <param name="registry">The request types that the installation offers.</param>
    /// <exception cref="InvalidOperationException">The generated schema lacks a parameter of the tool.</exception>
    internal static void Declare(Tool tool, RequestRegistry<DesignerRequestOperations> registry)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(registry);
        RequestToolSchema.Declare(tool, registry, "Designer");
        bool connected = registry.Kind == InstallationKind.Connected;
        if (connected)
        {
            DescribeTarget(tool, ConnectedTarget);
        }

        tool.Description = RequestToolSchema.Phrases(registry) is { } does
            ? $"Changes Designer models{(connected ? " on this PC" : "")} with one typed request: {does}. Before the first use of a type, " +
                $"read its contract with {DesignerReadTools.ReadName}: {registry.CatalogueAddress} lists the types with their versions, and " +
                $"{ContractAddress.Template} is one contract. An edit carries the version of the latest read as expectedVersion." +
                (connected ? " Nothing reaches the host." : "")
            : $"This installation offers no typed request to change Designer. {registry.CatalogueAddress} lists none.";
    }

    /// <summary>
    /// The text of the target on a PC that is connected to a host. The addresses of the host and of this PC have the same
    /// form, so the text says which of them the tool changes.
    /// </summary>
    internal const string ConnectedTarget =
        "An address read from this PC, from designer_catalog, designer_read or an earlier receipt. A read with storage connected " +
        "shows the host's models, which this tool does not change.";

    private static void DescribeTarget(Tool tool, string text)
    {
        if (JsonNode.Parse(tool.InputSchema.GetRawText()) is not JsonObject schema
            || schema["properties"]?["target"] is not JsonObject target)
        {
            throw new InvalidOperationException($"Designer tool '{tool.Name}' must declare its target.");
        }

        target["description"] = text;
        tool.InputSchema = JsonSerializer.SerializeToElement(schema);
    }
}
