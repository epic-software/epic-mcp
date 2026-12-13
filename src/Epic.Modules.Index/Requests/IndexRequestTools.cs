using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Requests;
using Epic.Mcp;
using Epic.Requests;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index.Requests;

/// <summary>
/// Offers typed requests to a model: one tool that takes a request, and one that reads the contract of a request type.
/// </summary>
/// <remarks>
/// <para>
/// Both tools return text only: no structured content and no output schema. A model tool has one form of result,
/// because no client documents which of two forms it hands a model.
/// </para>
/// <para>
/// <see cref="Change"/> is thin. It hands the arguments to the pipeline as an envelope and writes the receipt as
/// text. The pipeline finds the request type, demands the actions the type declares, checks the request against
/// its contract and runs it. A refusal comes back as an error result whose text is the receipt and whose metadata
/// carries the failure, as every other failed Index tool call does.
/// </para>
/// <para>
/// The schema of <see cref="Change"/> lists the names of the request types for a model, and the registry of the
/// installation answers for every name. So a name that the installation does not offer gets the same receipt in
/// every spelling.
/// </para>
/// <para>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text of a
/// method into the input schema, where a model reads it. <see cref="Declare"/> completes what the registry of the
/// installation decides: the names of the request types and the words that say what they do.
/// </para>
/// </remarks>
/// <param name="requests">The request types of the installation, the pipeline and the operations of the storage on this PC.</param>
/// <param name="authorization">The permissions and the budget of the caller.</param>
internal sealed partial class IndexRequestTools(IndexRequests requests, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Names the tool that takes a typed request.
    /// </summary>
    internal const string ChangeName = "index_change";

    /// <summary>
    /// Names the tool that reads what an address names.
    /// </summary>
    internal const string ReadName = "index_read";

    // The tool is the door. A model calls it, and a PC has one person, so the origin names nobody.
    private static readonly RequestOrigin s_origin = new(RequestDoor.ModelTool);

    private const string NoContract =
        "index_read reads the contracts of request types in this installation: " + ContractAddress.Prefix + IndexRequestTypes.Module +
        " for the list of request types, or " + ContractAddress.Template + " for one contract.";

    /// <summary>
    /// Takes one typed request and answers with its receipt.
    /// </summary>
    /// <param name="type">Name of the request type.</param>
    /// <param name="version">Version of the contract you read.</param>
    /// <param name="requestId">New GUID for this request. Reuse it only to repeat the identical request.</param>
    /// <param name="target">Address the request acts on.</param>
    /// <param name="input">The fields of the request type, as its contract gives them.</param>
    /// <param name="preconditions">What must hold, such as expectedRevision. The contract names them.</param>
    /// <param name="cancellationToken">Cancels the request before it commits.</param>
    /// <returns>The receipt as one block of JSON text: what the request made, or why it was refused and what that settled.</returns>
    [McpServerTool(Name = ChangeName, Title = "Change Epic Index", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Changes Epic Index on this PC with one typed request.")]
    public async partial ValueTask<CallToolResult> Change([ResolvedByTool] string type, int version, Guid requestId, string target,
        JsonElement input, JsonElement? preconditions = null, CancellationToken cancellationToken = default) =>
        ToolResults.Receipt(await requests.Pipeline.RunAsync(new(type, version, requestId, target, preconditions, input), s_origin, authorization,
            requests.Local, cancellationToken));

    /// <summary>
    /// Reads the list of request types of this installation, or the contract of one.
    /// </summary>
    /// <remarks>
    /// The tool reads contracts only. The addresses of documents and dossiers are not read here yet.
    /// </remarks>
    /// <param name="address">epic://contracts/index for the list of request types, or epic://contracts/{type}/{version} for one contract.</param>
    /// <returns>The list or the contract as one block of JSON text.</returns>
    [McpServerTool(Name = ReadName, Title = "Read a contract of Epic Index", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Reads the contract of a request type of index_change, or the list of the request types that this installation offers. A contract holds what the type does, its target, its preconditions, the JSON Schema of its input and one example.")]
    public partial CallToolResult Read(string address) =>
        IndexToolEnvelope.Instance.Run(authorization, [IndexActions.Read], writes: false, () =>
        {
            if (!ContractAddress.IsContractAddress(address))
            {
                throw new IndexRuleException(NoContract, nameof(address));
            }

            return ToolResults.Text(RequestContracts.Read(requests.Registry, ChangeName, address)
                ?? throw new IndexNotFoundException(
                    $"This installation offers no request type at that address. {requests.Registry.CatalogueAddress} lists the request types it offers."));
        });

    /// <summary>
    /// Completes the definition of <see cref="Change"/> with what the registry of the installation decides.
    /// </summary>
    /// <remarks>
    /// The description names the request types in plain words, because a client that searches tools reads names and
    /// descriptions and would not find a type that only a contract mentions. It names no version: an installation can
    /// serve several versions of a type and retire the first, and the list of request types says which it serves. The
    /// schema lists the names of the types, and declares the two members that hold JSON of the request type as objects.
    /// </remarks>
    /// <param name="tool">The protocol definition of <see cref="Change"/>, as the SDK generated it.</param>
    /// <param name="registry">The request types that the installation offers.</param>
    /// <param name="connected">True when the installation is connected to a host.</param>
    /// <exception cref="InvalidOperationException">The generated schema lacks a parameter of the tool.</exception>
    internal static void Declare(Tool tool, RequestRegistry<IndexRequestOperations> registry, bool connected)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(registry);
        if (JsonObject.Create(tool.InputSchema) is not { } schema || schema["properties"] is not JsonObject properties)
        {
            throw new InvalidOperationException($"Index tool '{tool.Name}' must declare an object input schema.");
        }

        // The tool is one door for a request: its arguments are the members of a request and nothing else.
        if (!properties.Select(property => property.Key).ToHashSet(StringComparer.Ordinal).SetEquals(RequestEnvelope.Names.All))
        {
            throw new InvalidOperationException(
                $"Index tool '{tool.Name}' must take the members of a request, {string.Join(", ", RequestEnvelope.Names.All)}, and no other argument.");
        }

        Redeclare(tool, properties, RequestEnvelope.Names.Type, new JsonObject
        {
            ["type"] = "string",
            ["enum"] = new JsonArray([.. registry.TypeNames.Select(name => (JsonNode)name)])
        });
        Redeclare(tool, properties, RequestEnvelope.Names.Preconditions, new JsonObject { ["type"] = new JsonArray("object", "null"), ["default"] = null });
        Redeclare(tool, properties, RequestEnvelope.Names.Input, new JsonObject { ["type"] = "object" });
        tool.InputSchema = JsonSerializer.SerializeToElement(schema);
        tool.Description = Describe(registry, connected);
    }

    // Replaces the schema of one parameter and keeps the description that the documentation of the method gave it.
    private static void Redeclare(Tool tool, JsonObject properties, string name, JsonObject declared)
    {
        if (properties[name] is not JsonObject generated || generated["description"] is not { } description)
        {
            throw new InvalidOperationException($"Index tool '{tool.Name}' must describe its parameter '{name}'.");
        }

        declared["description"] = description.DeepClone();
        properties[name] = declared;
    }

    private static string Describe(RequestRegistry<IndexRequestOperations> registry, bool connected)
    {
        string[] phrases = [.. registry.Requests.Select(request => request.Text.Phrase).Distinct(StringComparer.Ordinal)];
        string does = phrases.Length < 2 ? string.Concat(phrases) : $"{string.Join(", ", phrases[..^1])} or {phrases[^1]}";
        return $"Changes Epic Index on this PC with one typed request: {does}. Before the first use of a type, read its contract with " +
            $"{ReadName}: {registry.CatalogueAddress} lists the types with their versions, and {ContractAddress.Template} is one contract. " +
            "Every change adds: nothing is overwritten or deleted" +
            (connected ? ", and nothing reaches the host." : ".");
    }
}
