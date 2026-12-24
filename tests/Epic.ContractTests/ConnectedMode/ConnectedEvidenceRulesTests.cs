using System.Text;
using System.Text.Json.Nodes;
using Epic.Designer;
using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Designer.Requests;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Modules.Designer;
using Epic.Requests;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// What a connected PC does not do for a host or for a model that steers it: read another repository than the one that is
/// named, send source text that the person did not allow, send as somebody else, or report a stored write as not stored.
/// </summary>
[Property("Boundary", "Contract")]
[ParallelLimiter<EvidenceHostLimit>]
public sealed class ConnectedEvidenceRulesTests
{
    private const string Requirement = "designer-connected-evidence";
    private const string Service = "https://dev.azure.com/northwind";
    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;
    private static readonly ResolvedGitSource s_source =
        new("GitHub", new Uri("https://github.com/"), "https://github.com/energy", "42", "energy/pricing", "pricing");

    /// <summary>
    /// A source of the host whose ID belongs to another repository than its labels say is not read, by any tool.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("https://github.com/energy", "energy/website", "website")]
    [Arguments("https://github.com/public", "public/pricing", "pricing")]
    public async Task Source_WhoseIdBelongsToAnotherRepository_IsNotRead(string organization, string locator, string name, CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        _ = await app.RegisterProviderAsync("GitHub", "https://github.com/", cancellationToken);
        Guid source = (await app.Host.Local<IDesignerSourceRecords>().RegisterAsync(s_workspace,
            s_source with { ProviderOrganization = organization, RepositoryLocator = locator, RepositoryName = name }, "person-two", cancellationToken)).Id;
        bool headRead = false;
        app.Git.HeadOverride = _ =>
        {
            headRead = true;
            return Task.FromResult(EvidenceArrangement.Head);
        };

        // Act
        CallToolResult[] results =
        [
            await app.Pc.CallAsync("designer_git_source_inspect",
                new { workspaceId = s_workspace, sourceId = source, refName = EvidenceArrangement.Branch, storage = "connected" }, cancellationToken),
            await app.Pc.CallAsync("designer_git_code_inspect", new
            {
                request = new InspectGitCode(s_workspace, source, EvidenceArrangement.Branch, EvidenceArrangement.Head, [new("src/Quote.cs", 3, 4)]),
                storage = "connected"
            }, cancellationToken),
            await app.RecordAsync(app.Assessment(source), includeSource: true, cancellationToken)
        ];

        // Assert
        await Assert.That(results.Select(result => (result.IsError, ConnectedIndexServer.MessageOf(result)
            .Contains("Register the repository that you mean on the host again", StringComparison.Ordinal)))).IsEquivalentTo(Enumerable.Repeat(((bool?)true, true), 3));
        await Assert.That((app.Git.Captures, headRead, app.Host.Rows().Length)).IsEqualTo((0, false, 0));
    }

    /// <summary>
    /// Without the setting of the person, a call that asks to send source text reads and sends nothing and names the setting.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Record_IncludeSourceThatThePersonDidNotAllow_SendsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken, sourceText: false);
        Guid source = (await app.RegisterSourceAsync(cancellationToken))["id"]!.GetValue<Guid>();
        int before = app.Host.Rows().Length;

        // Act
        CallToolResult refused = await app.RecordAsync(app.Assessment(source), includeSource: true, cancellationToken);
        (int captures, int rows) = (app.Git.Captures, app.Host.Rows().Length);
        CallToolResult without = await app.RecordAsync(app.Assessment(source), includeSource: false, cancellationToken);

        // Assert
        await Assert.That((refused.IsError, captures, rows)).IsEqualTo((true, 0, before));
        await Assert.That(ConnectedIndexServer.MessageOf(refused)).Contains(ConnectedDesignerPc.SourceTextInstruction);
        await Assert.That(ConnectedDesignerPc.Content(without)["locations"]![0]!["excerpt"] is null).IsTrue();
    }

    /// <summary>
    /// An argument that means something only on a host is refused for a recording on this PC, and nothing is recorded.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("domainId", null)]
    [Arguments("scenarioId", null)]
    [Arguments("includeSource", null)]
    [Arguments("includeSource", "local")]
    public async Task Record_ArgumentForAHostWithoutConnectedStorage_IsRefused(string argument, string? storage, CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        var arguments = new Dictionary<string, object?>
        {
            ["request"] = app.Assessment(Guid.NewGuid()),
            [argument] = argument == "includeSource" ? true : "value"
        };
        if (storage is not null)
        {
            arguments["storage"] = storage;
        }

        // Act
        CallToolResult actual = await app.Pc.CallAsync("designer_implementation_update_record", arguments, cancellationToken);

        // Assert
        await Assert.That((actual.IsError, app.Git.Captures)).IsEqualTo((true, 0));
        await Assert.That(ConnectedIndexServer.MessageOf(actual)).Contains("apply only with storage connected");
    }

    /// <summary>
    /// A title of the provider that the host would refuse is made fit to store, because nobody can correct it here.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task LinkWorkItem_TitleThatTheHostWouldRefuse_IsMadeFit(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        Guid boards = await app.RegisterProviderAsync("AzureDevOps", Service, cancellationToken);
        app.Boards.Title = "Pay\u202Eroll\t" + new string('x', 500);

        // Act
        _ = ConnectedDesignerPc.Content(await app.Pc.CallAsync("designer_requirement_work_item_link",
            new { workspaceId = s_workspace, requirementId = "REQ-PRICE", providerConnectionId = boards, locator = "7", storage = "connected" },
            cancellationToken));

        // Assert
        string title = (await app.Host.Local<IDesignerTraces>().ReadRequirementAsync(s_workspace, "REQ-PRICE", cancellationToken)).WorkItems.Single().Item!.Title;
        await Assert.That((title.Length, title[..9], title[^4..])).IsEqualTo((400, "Payroll x", "x..."));
    }

    /// <summary>
    /// A write that the host applied and that cannot be read back is reported as unknown, not as one that was not stored.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("source", """[{"kind":"registered","address":"ADDRESS"}]""")]
    [Arguments("source", "[]")]
    [Arguments("workItem", "[]")]
    [Arguments("evidence", """[{"kind":"created","address":"ADDRESS"}]""")]
    public async Task Write_AppliedAndNotReadBack_IsUnknown(string kind, string effects, CancellationToken cancellationToken)
    {
        // Arrange
        string address = DesignerAddress.OfSource(s_workspace, new("79000000-0000-0000-0000-000000000001"));
        ScriptedHost host = Applied(new ScriptedHost(), effects.Replace("ADDRESS", address, StringComparison.Ordinal)).Answer(403).Answer(403);
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);

        // Act
        Func<Task> write = kind switch
        {
            "source" => () => client.GetRequiredKeyedService<IDesignerSourceRecords>(DesignerStorage.Connected)
                .RegisterAsync(s_workspace, s_source, null, cancellationToken),
            "workItem" => () => client.GetRequiredKeyedService<IDesignerWorkItemRecords>(DesignerStorage.Connected)
                .LinkRequirementAsync(s_workspace, "REQ-1", Item(), null, cancellationToken),
            _ => () => client.GetRequiredKeyedService<IDesignerEvidenceRecords>(DesignerStorage.Connected).RecordAsync(Update(), null, cancellationToken)
        };
        DesignerStorageException failure = (await Assert.That(write).ThrowsExactly<DesignerStorageException>())!;

        // Assert
        await Assert.That((failure.OutcomeUnknown, failure.Message.Contains("could not be read back", StringComparison.Ordinal))).IsEqualTo((true, true));
    }

    /// <summary>
    /// After an unconfirmed send, an answer to the repeat that does not prove that the first was not applied leaves the outcome unknown.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(413, null)]
    [Arguments(403, null)]
    [Arguments(404, null)]
    [Arguments(429, null)]
    [Arguments(200, """{"outcome":"rejected","requestId":"ID","code":"request_id_reused","message":"Used."}""")]
    [Arguments(200, """{"outcome":"rejected","requestId":"ID","code":"not_allowed","message":"No."}""")]
    [Arguments(200, """{"outcome":"rejected","requestId":"ID","code":"head_changed","message":"Changed."}""")]
    public async Task SendPrimitive_RepeatThatIsRefused_LeavesTheOutcomeUnknown(int status, string? receipt, CancellationToken cancellationToken)
    {
        // Arrange
        var request = new Guid("77000000-0000-0000-0000-000000000009");
        ScriptedHost host = new ScriptedHost().Fail(new HttpRequestException("lost"))
            .Answer(status, receipt?.Replace("ID", request.ToString("D"), StringComparison.Ordinal));
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);

        // Act
        DesignerStorageException failure = (await Assert.That(() => UnlinkAsync(client, request, cancellationToken))
            .ThrowsExactly<DesignerStorageException>())!;

        // Assert
        await Assert.That((failure.OutcomeUnknown, host.Requests.Count)).IsEqualTo((true, 2));
    }

    /// <summary>
    /// The one refusal that proves that no send was applied settles the outcome.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task SendPrimitive_RepeatThatProvesNothingWasApplied_SettlesTheOutcome(CancellationToken cancellationToken)
    {
        // Arrange
        var request = new Guid("77000000-0000-0000-0000-000000000009");
        ScriptedHost host = new ScriptedHost().Fail(new HttpRequestException("lost"))
            .Answer(200, $$"""{"outcome":"not_committed","requestId":"{{request:D}}","code":"storage_unavailable","message":"Not stored."}""");
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);

        // Act
        DesignerStorageException failure = (await Assert.That(() => UnlinkAsync(client, request, cancellationToken))
            .ThrowsExactly<DesignerStorageException>())!;

        // Assert
        await Assert.That(failure.OutcomeUnknown).IsFalse();
    }

    /// <summary>
    /// When somebody else signs in between the send and its repeat, the repeat does not go out.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task SendPrimitive_AnotherSignInBeforeTheRepeat_SendsNothingMore(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Fail(new HttpRequestException("lost")).Answer(200, "{}");
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport, new ReplacedSignIn { ReplaceAfter = 1 });

        // Act
        DesignerStorageException failure = (await Assert.That(() => UnlinkAsync(client, Guid.NewGuid(), cancellationToken))
            .ThrowsExactly<DesignerStorageException>())!;

        // Assert
        await Assert.That((failure.OutcomeUnknown, host.Requests.Count, host.AnswersLeft)).IsEqualTo((true, 1, 1));
    }

    /// <summary>
    /// One tool call is one person on the host: when somebody else signs in during it, the next request does not go out.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Record_AnotherSignInDuringTheCall_RecordsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var tokens = new ReplacedSignIn();
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken, tokens: tokens);
        Guid source = (await app.RegisterSourceAsync(cancellationToken))["id"]!.GetValue<Guid>();
        app.Git.BeforeReturningLocations = () => tokens.ReplaceAfter = 0;

        // Act
        CallToolResult actual = await app.RecordAsync(app.Assessment(source), includeSource: false, cancellationToken);

        // Assert
        await Assert.That((actual.IsError, app.Git.Captures, app.Host.Rows().Count(row => row.Type == RecordImplementationUpdateRequest.TypeName)))
            .IsEqualTo((true, 1, 0));
    }

    /// <summary>
    /// A list of the sources of a host follows the pages, and names who reported each source.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListSources_OfTheHost_NamesWhoReportedThem(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        for (int index = 1; index <= 201; index++)
        {
            _ = await app.Host.Local<IDesignerSourceRecords>().RegisterAsync(s_workspace,
                s_source with { NativeRepositoryId = $"{index}", RepositoryLocator = $"energy/r{index}", RepositoryName = $"r{index}" }, "person-two", cancellationToken);
        }

        // Act
        JsonObject actual = ConnectedDesignerPc.Content(
            await app.Pc.CallAsync("designer_git_source_list", new { workspaceId = s_workspace, storage = "connected" }, cancellationToken));

        // Assert
        await Assert.That((actual["sources"]!.AsArray().Count, actual.ContainsKey("moreSources"))).IsEqualTo((201, false));
        await Assert.That(actual["sources"]!.AsArray().Select(source => source!["recordedBy"]!.GetValue<string>()).Distinct()).IsEquivalentTo(["person-two"]);
    }

    /// <summary>
    /// A list stops at its maximum, however many sources the host holds, and says that there are more.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListSources_MoreThanTheMaximum_StopsAndSaysSo(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new EndlessSources();
        var sources = new ConnectedDesignerSources(host, null!, null!, null!, null!, TimeProvider.System);

        // Act
        GitSourceCatalog actual = await sources.ListSourcesAsync(s_workspace, cancellationToken);

        // Assert
        await Assert.That((actual.Sources.Length, actual.MoreSources, host.Pages)).IsEqualTo((1000, true, 5));
    }

    private static ScriptedHost Applied(ScriptedHost host, string effects) => host.Answer(async (request, token) =>
    {
        string id = JsonNode.Parse(await request.Content!.ReadAsStringAsync(token))!["requestId"]!.GetValue<string>();
        return ScriptedHost.Response(200, Encoding.UTF8.GetBytes($$"""{"outcome":"applied","requestId":"{{id}}","effects":{{effects}}}"""),
            "application/json");
    });

    private static Task<RequestMade> UnlinkAsync(ServiceProvider client, Guid request, CancellationToken cancellationToken) =>
        client.GetRequiredService<DesignerHostRequests>().SendAsync(UnlinkScenarioWorkItemRequest.TypeName,
            DesignerAddress.OfScenario(s_workspace, "D", "s"), new UnlinkWorkItemInput(Guid.NewGuid().ToString("D")), cancellationToken, request);

    private static ResolvedWorkItem Item() => new("AzureDevOps", new Uri(Service),
        new("7", "#7", "Title", new Uri(Service + "/Sales/_workitems/edit/7"), "northwind"));

    private static CompleteImplementationUpdate Update() => new("D", "s", new(s_workspace, Guid.NewGuid(), "REQ-1", Guid.NewGuid(),
        EvidenceArrangement.Branch, EvidenceArrangement.Head, new string('0', 64), new string('0', 64), null, EvidenceArrangement.UpdateId,
        ImplementationAssessment.Implemented, "Kept.", null, []), ConnectedDesignerHost.Now, []);

    /// <summary>
    /// A host that has another page of 200 sources after every page.
    /// </summary>
    private sealed class EndlessSources : IDesignerSourceRecords
    {
        internal int Pages { get; private set; }

        public Task<RecordedGitSources> ListAsync(Guid workspaceId, int skip, CancellationToken cancellationToken)
        {
            Pages++;
            return Task.FromResult(new RecordedGitSources([.. Enumerable.Range(skip, 200).Select(index => new GitSourceDetail(Guid.NewGuid(), workspaceId,
                Guid.Empty, "github", "https://github.com/energy", $"{index}", $"energy/r{index}", $"r{index}"))], skip + 200));
        }

        public Task<GitSourceDetail> RegisterAsync(Guid workspaceId, ResolvedGitSource source, string? author, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<RecordedGitSource> ReadAsync(Guid workspaceId, Guid sourceId, string? refName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// A sign-in that another person replaces after a number of requests. The token stays one that the test host takes.
    /// </summary>
    private sealed class ReplacedSignIn : IHostAccessTokens
    {
        internal int ReplaceAfter { get; set; } = int.MaxValue;

        public ValueTask<HostAccess?> CurrentAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<HostAccess?>(new(ConnectedIndex.Token, ReplaceAfter-- > 0 ? "sign-in-one" : "sign-in-two"));

        public ValueTask<HostAccess?> RenewAsync(HostAccess refused, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No request of this test is refused.");
    }
}
