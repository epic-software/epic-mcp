using System.Text.Json;
using Epic.ContractTests.ConnectedMode;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Pairing;
using Epic.Index.Requests;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Modules.Index.Pairing;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Verifies what the six tools that carry an index between this PC and the host declare, and that an installation
/// without a host lists and refuses them.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexPublishingSurfaceTests
{
    private const string ModelOnly = "model";
    private const string AppOnly = "app";

    /// <summary>
    /// Three of the tools are for a model only and three for the view only. Each declares whether it writes, that it
    /// replaces nothing and that a repeat is safe. It declares the open world when the installation is connected,
    /// because its call then reaches the host.
    /// </summary>
    /// <param name="connected">Whether the installation is connected to a host.</param>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C20")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Tools_OfEitherMode_DeclareTheirCallersAndTheirHints(bool connected, CancellationToken cancellationToken)
    {
        // Arrange
        (string Name, string Callers, bool ReadOnly)[] expected =
        [
            ("index_fetch", ModelOnly, false), ("index_publish_preview", ModelOnly, true), ("index_publish", ModelOnly, false),
            ("index_local_copy_compare", AppOnly, true), ("index_local_copy_fetch", AppOnly, false), ("index_local_copy_publish", AppOnly, false)
        ];

        // Act
        IReadOnlyList<Tool> tools = await ListAsync(connected, cancellationToken);

        // Assert
        (string Name, string Callers, bool? ReadOnly, bool? Destructive, bool? Idempotent, bool? OpenWorld)[] declared =
        [
            .. expected.Select(tool => tools.Single(listed => listed.Name == tool.Name)).Select(tool => (tool.Name, Callers(tool),
                tool.Annotations?.ReadOnlyHint, tool.Annotations?.DestructiveHint, tool.Annotations?.IdempotentHint, tool.Annotations?.OpenWorldHint))
        ];
        await Assert.That(declared).IsEquivalentTo(
            expected.Select(tool => (tool.Name, tool.Callers, (bool?)tool.ReadOnly, (bool?)false, (bool?)true, (bool?)connected)),
            CollectionOrdering.Matching);
    }

    /// <summary>
    /// A model reads the name, the description and the arguments that the design gives each tool, word for word. The
    /// tools declare no output schema, and none of them has an argument that claims the person's yes.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task ToolsForAModel_Definitions_AreThoseOfTheDesign(CancellationToken cancellationToken)
    {
        // Arrange
        string[] expected =
        [
            Definition("index_fetch",
                "Brings what is only on the host into the copy of an index on this PC: folders, documents and the newest revision of each dossier where the host is ahead. Makes the copy when there is none. Writes nothing to the host and overwrites nothing local. Returns what was brought and what was left, with the reason. " + ThirdPartyText.ToolDescription,
                "address", ("address", "string", "Address of an index, or of one dossier to fetch only that dossier and its sources.", null),
                ("takeHost", "boolean", "For one dossier that changed in both places: save the version of the host as the next local revision. The local work stays readable as earlier revisions.", "false")),
            Definition("index_publish_preview",
                "Shows what index_publish would send to the host for an index or one dossier, and what it would leave and why. Changes nothing. Returns the plan that index_publish takes. Show the person what would be sent before you publish. " + ThirdPartyText.ToolDescription,
                "address", ("address", "string", "Address of an index, or of one dossier to publish only that dossier and its sources.", null),
                ("publishMine", "boolean", "For one dossier that changed in both places: publish the local version as the next revision on the host. The version of the host stays readable there.", "false")),
            Definition("index_publish",
                "Sends local changes of an index to the host, where everyone who signs in there reads them. Takes the plan of index_publish_preview and sends exactly that. Epic asks the person once before it sends anything. Refused when either place changed since the preview. Returns what was sent, what was already there and what was left. " + ThirdPartyText.ToolDescription,
                "plan", ("plan", "string", "The plan from index_publish_preview.", null))
        ];

        // Act
        IReadOnlyList<Tool> tools = await ListAsync(connected: true, cancellationToken);

        // Assert
        Tool[] actual = [.. new[] { "index_fetch", "index_publish_preview", "index_publish" }.Select(name => tools.Single(tool => tool.Name == name))];
        await Assert.That(actual.Select(Definition)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(actual.Where(tool => tool.OutputSchema is not null)).IsEmpty();
    }

    /// <summary>
    /// Leaving <c>index.write</c> out of the allow-list stops every write of the Index tools, on this PC and on the
    /// host, as the security guide says. Every tool that declares a write is called, so a tool that is added later and
    /// leaves the demand out fails here.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task ToolsThatWrite_WithoutThePermissionToWrite_AreAllRefused(CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing();
        await using IndexPublishingSession session = await IndexPublishingSession.StartAsync(pairing, new InMemoryPublishReceipts(), cancellationToken,
            "accept", apps: true, authorization: new CapabilityAuthorization("index.read,index.share"));
        string[] writers =
        [
            .. (await session.Client.ListToolsAsync(cancellationToken: cancellationToken))
                .Where(tool => tool.ProtocolTool.Annotations?.ReadOnlyHint != true).Select(tool => tool.Name)
        ];

        // Act
        var kinds = new List<(string Tool, string? Kind)>();
        foreach (string tool in writers)
        {
            kinds.Add((tool, ConnectedIndexServer.FailureOf(await session.CallAsync(tool, WriteArguments(tool), cancellationToken)).Kind));
        }

        // Assert
        await Assert.That(kinds).IsEquivalentTo(writers.Select(tool => (tool, (string?)"Forbidden")));
        await Assert.That(writers).Contains("index_publish");
        await Assert.That(writers).Contains("index_local_copy_publish");
        await Assert.That((pairing.Calls.Count, session.Questions.Count)).IsEqualTo((0, 0));
    }

    /// <summary>
    /// An installation without a host offers the tools under the same names and refuses each call with the words that
    /// the pairing refuses it with: the installation is not connected to a host. The member of the refusal says the
    /// same to a caller that acts on it.
    /// </summary>
    /// <param name="tool">The name of the tool.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C03")]
    [Arguments("index_fetch")]
    [Arguments("index_publish_preview")]
    [Arguments("index_publish")]
    [Arguments("index_local_copy_compare")]
    [Arguments("index_local_copy_fetch")]
    [Arguments("index_local_copy_publish")]
    public async Task Tool_OnAnInstallationWithoutAHost_IsListedAndRefused(string tool, CancellationToken cancellationToken)
    {
        // Arrange
        static T NotConnected<T>() => throw new IndexRuleException(PairingTexts.NotConnected, PairingRefusals.Connection);
        var pairing = new ScriptedIndexPairing
        {
            Compare = NotConnected<IndexComparison>,
            Fetch = NotConnected<IndexTransfer>,
            Plan = NotConnected<PublishPlan>
        };
        await using IndexPublishingSession session = await IndexPublishingSession.StartAsync(pairing, new InMemoryPublishReceipts(), cancellationToken,
            "accept", apps: true, connected: false);
        object arguments = tool switch
        {
            "index_fetch" or "index_publish_preview" => new { address = TransferSamples.IndexAddressText },
            "index_publish" or "index_local_copy_publish" => new { plan = TransferSamples.Plan().ToText() },
            _ => new { workspaceId = TransferSamples.Workspace, shortKey = TransferSamples.ShortKey }
        };

        // Act
        bool listed = (await session.Client.ListToolsAsync(cancellationToken: cancellationToken)).Any(offered => offered.Name == tool);
        CallToolResult result = await session.CallAsync(tool, arguments, cancellationToken);

        // Assert
        await Assert.That(listed).IsTrue();
        await Assert.That(ConnectedIndexServer.FailureOf(result).Kind).IsEqualTo("Validation");
        await Assert.That(ConnectedIndexServer.MessageOf(result)).Contains(PairingTexts.NotConnected);
        await Assert.That(IndexPublishingSession.MemberOf(result)).IsEqualTo("connection");
        await Assert.That(session.Questions).IsEmpty();
    }

    // The arguments of a call that would write, for each Index tool that declares a write. A tool that takes a storage names the host.
    private static object WriteArguments(string tool)
    {
        Guid workspaceId = TransferSamples.Workspace;
        const string shortKey = TransferSamples.ShortKey;
        const string storage = "connected";
        Guid dossierId = TransferSamples.Dossier;
        return tool switch
        {
            "index_create" => new { workspaceId, shortKey, title = "Architecture", storage },
            "index_folder_create" => new { workspaceId, shortKey, name = "Decisions", storage },
            "index_upload" => new
            {
                uploadId = Guid.NewGuid(),
                workspaceId,
                shortKey,
                folderId = Guid.NewGuid(),
                fileName = "adr-0042.md",
                contentText = "# ADR 42",
                storage
            },
            "index_document_summary_request" => new { workspaceId, shortKey, documentId = TransferSamples.Document, suggestTitle = true, storage },
            "index_document_summary_save" => new { requestId = Guid.NewGuid(), sentences = new[] { "Evidence for the claim." } },
            "index_dossier_save" => new
            {
                workspaceId,
                shortKey,
                draft = new DossierDraft(dossierId, TransferSamples.Newest, null, "Payment architecture", "", "Summary",
                    new DossierPageDraft(Guid.NewGuid(), "Main", "Main body"), [], [], []),
                storage
            },
            "index_dossier_upload" => new
            {
                workspaceId,
                shortKey,
                dossierId,
                uploadRevisionId = TransferSamples.Newest,
                fileName = "adr-0042.md",
                contentText = "# ADR 42",
                storage
            },
            "index_change" => new
            {
                type = CreateIndexRequest.TypeName,
                version = 1,
                requestId = Guid.NewGuid(),
                target = IndexAddress.OfWorkspace(workspaceId),
                input = new { shortKey, title = "Architecture" }
            },
            "index_fetch" => new { address = TransferSamples.IndexAddressText },
            "index_local_copy_fetch" => new { workspaceId, shortKey },
            "index_publish" or "index_local_copy_publish" => new { plan = TransferSamples.Plan().ToText() },
            _ => throw new InvalidOperationException($"No arguments are known for {tool}.")
        };
    }

    private static Task<IReadOnlyList<Tool>> ListAsync(bool connected, CancellationToken cancellationToken) =>
        ToolSurface.ListAsync(LocalIndexModule.Create(NoDatabase.Path, connected ? ConnectedIndex.Settings : null), cancellationToken: cancellationToken);

    private static string Callers(Tool tool) =>
        string.Join(' ', tool.Meta?["ui"]?["visibility"]?.AsArray().Select(caller => caller!.GetValue<string>()) ?? []);

    private static string Definition(Tool tool) => Definition(tool.Name, tool.Description ?? "",
        string.Join(' ', tool.InputSchema.GetProperty("required").EnumerateArray().Select(name => name.GetString())),
    [
        .. tool.InputSchema.GetProperty("properties").EnumerateObject().Select(argument => (argument.Name,
            argument.Value.GetProperty("type").GetString()!, argument.Value.GetProperty("description").GetString()!,
            argument.Value.TryGetProperty("default", out JsonElement value) ? value.GetRawText() : null))
    ]);

    // What a model reads of a tool, in one text: the name, the description, the arguments it must give and each argument.
    private static string Definition(string name, string description, string required,
        params (string Name, string Type, string Text, string? Default)[] arguments) =>
        string.Join('\n',
        [
            name, description, $"required: {required}",
            .. arguments.Select(argument => $"{argument.Name}: {argument.Type}, default {argument.Default ?? "none"}: {argument.Text}")
        ]);
}
