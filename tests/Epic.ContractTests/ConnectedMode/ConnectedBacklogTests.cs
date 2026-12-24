using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Epic.Backlog;
using Epic.Backlog.Data.Sql;
using Epic.Backlog.Domain;
using Epic.Database.Migrations;
using Epic.Designer.Contracts;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Backlog;
using Epic.Modules.Backlog.Api;
using Epic.Modules.Backlog.Composition;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Composition;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Exercises the actual host routes through the installed MCP tools, with independent databases sharing a workspace ID.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedBacklogTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private static Guid Workspace => CatalogSeed.Workspace;
    private string Local => Path.Combine(_directory.Path, "private.db");

    /// <inheritdoc />
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The plan commits first, so the old plan and the new wording never exist together.
    /// </summary>
    [Test]
    [Timeout(60_000)]
    [EpicRequirement("REQ-BLG01")]
    public async Task ReadDuringPlanAndWordingEdits_KeepsOneSnapshot(CancellationToken cancellationToken)
    {
        await Prepare(Local, cancellationToken);
        await using WebApplication host = Server(Local, designer: true);
        using IServiceScope readerScope = host.Services.CreateScope();
        using IServiceScope writerScope = host.Services.CreateScope();
        IBacklogOperations reader = readerScope.ServiceProvider.GetRequiredService<IBacklogOperations>();
        IBacklogOperations writer = writerScope.ServiceProvider.GetRequiredService<IBacklogOperations>();
        IDesignerDefinitions definitions = host.Services.GetRequiredService<IDesignerDefinitions>();
        IDesignerProcesses processes = host.Services.GetRequiredService<IDesignerProcesses>();
        string domain = (await definitions.SaveDomainAsync(Workspace, null, new("Orders", "Track customer orders.", null, null, null, "Draft"), cancellationToken)).Id;
        _ = await writer.RequirementAsync(Workspace, new(Guid.NewGuid(), "R1", "Before"), cancellationToken);
        BacklogView before = await reader.ReadAsync(Workspace, cancellationToken);

        var historyRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        var limit = TimeSpan.FromSeconds(15);
        var commands = new ConcurrentQueue<PlanningCommand>();
        using var trace = new PlanningTrace(Local, command =>
        {
            string sql = command.CommandText;
            bool plan = sql.Contains("\"BacklogRevisions\"", StringComparison.Ordinal);
            bool wording = sql.Contains("FROM \"DesignerRequirements\"", StringComparison.Ordinal);
            if (plan || wording)
            {
                commands.Enqueue(new(wording, command.Connection!, command.Transaction));
            }

            // The picker reads names first. Pause once the history query has pinned the reader's WAL snapshot.
            if (plan && sql.Contains("\"Payload\"", StringComparison.Ordinal) && historyRead.TrySetResult()
                && !resume.Wait(limit, cancellationToken))
            {
                throw new TimeoutException("The writer did not finish both edits while the reader held its snapshot.");
            }
        });

        Task<BacklogView> pending = Task.Run(() => reader.ReadAsync(Workspace, cancellationToken), cancellationToken);
        PlanningCommand[] admission;
        BacklogView during;
        try
        {
            await historyRead.Task.WaitAsync(limit, cancellationToken);
            int start = commands.Count;
            _ = await writer.SaveAsync(Workspace, new(Guid.NewGuid(), before.Version, Milestone: new("m1", "Pilot")), cancellationToken);
            admission = [.. commands.Skip(start)];
            _ = await writer.RequirementAsync(Workspace, new(Guid.NewGuid(), "R1", "After",
                before.Requirements.Single().DescriptionVersion), cancellationToken);
            _ = await processes.SaveScenarioAsync(new(Workspace, domain, "new-order", "New order",
                new("Acquire an order", new(["Customer exists"], []), new("Sales", "Customer requests a quote",
                    ["Customer reference"], ["Read an incoming order"]), ["Order placed"], [], [], "Acquisition")), cancellationToken);
        }
        finally
        {
            resume.Set();
            during = await pending.WaitAsync(limit, cancellationToken);
        }

        await Assert.That(during.Plan.Revision).IsEqualTo(before.Plan.Revision);
        await Assert.That(during.Requirements.Single()).IsEqualTo(before.Requirements.Single());
        await Assert.That(during.Version).IsEqualTo(before.Version);
        await Assert.That(during.Scenarios).IsEmpty();
        PlanningCommand history = commands.First();
        PlanningCommand catalogue = commands.Last();
        await Assert.That(history.Wording).IsFalse();
        await Assert.That(catalogue.Wording).IsTrue();
        await Assert.That(history.Transaction).IsNotNull();
        await Assert.That(catalogue.Transaction).IsSameReferenceAs(history.Transaction!);

        // A new operation must check the receipt, plan and wording inside its own writer transaction.
        await Assert.That(admission.Any(c => !c.Wording)).IsTrue();
        await Assert.That(admission.Any(c => c.Wording)).IsTrue();
        await Assert.That(admission[0].Connection).IsNotSameReferenceAs(history.Connection);
        await Assert.That(admission[0].Transaction).IsNotNull();
        await Assert.That(admission.All(c => ReferenceEquals(c.Transaction, admission[0].Transaction))).IsTrue();

        BacklogView after = await reader.ReadAsync(Workspace, cancellationToken);
        await Assert.That(after.Plan.Revision).IsEqualTo(before.Plan.Revision + 1);
        await Assert.That(after.Requirements.Single().Description).IsEqualTo("After");
        await Assert.That(after.Scenarios.Single().ScenarioId).IsEqualTo("new-order");
    }

    /// <summary>
    /// The browser transport has to carry both the structured result and its escaped text representation.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-BLG01")]
    [EpicRequirement("backlog-wire")]
    public async Task ConnectedRead_PagesEveryRecordAndRejectsChangedSnapshots(CancellationToken cancellationToken)
    {
        string shared = Path.Combine(_directory.Path, "pages.db");
        await Prepare(shared, cancellationToken);
        await Prepare(Local, cancellationToken);
        await using WebApplication host = Server(shared);
        await host.StartAsync(cancellationToken);
        using var transport = new HostTransport(new Loopback(new Uri(host.Urls.Single())), TimeSpan.FromSeconds(30));
        using IServiceScope scope = host.Services.CreateScope();
        IBacklogOperations service = scope.ServiceProvider.GetRequiredService<IBacklogOperations>();
        Task<CallToolResult> Read(string? cursor) => Invoke(transport, "backlog_read",
            new { storage = "connected", workspaceId = Workspace, cursor }, cancellationToken);
        async Task Save(Func<string, PlanChange> change)
        {
            BacklogView current = await service.ReadAsync(Workspace, cancellationToken);
            _ = await service.SaveAsync(Workspace, change(current.Version), cancellationToken);
        }

        string[] ids = [.. Enumerable.Range(1, 12).Select(i => "R" + i.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        foreach (string id in ids)
        {
            _ = await service.RequirementAsync(Workspace, new(Guid.NewGuid(), id, new string('x', 100_000)), cancellationToken);
        }

        await Save(v => new(Guid.NewGuid(), v, Milestone: new("m1", "Pilot")));
        await Save(v => new(Guid.NewGuid(), v, Item: new("large", "Export", State: "Planned", MilestoneId: "m1", RequirementIds: ids)));
        await Save(v => new(Guid.NewGuid(), v, Baseline: new("m1", "Reviewed")));
        BacklogView expected = await service.ReadAsync(Workspace, cancellationToken);
        string? cursor = null;
        string? firstNext = null;
        var catalogue = new List<string>();
        var captures = new List<Baseline>();
        using var pieces = new MemoryStream();
        int reads = 0;
        do
        {
            CallToolResult answer = await Read(cursor);
            await Assert.That(JsonSerializer.SerializeToUtf8Bytes(answer, ModuleContract.Json).Length).IsLessThan(10 * 1024 * 1024);
            BacklogView view = Data<BacklogView>(answer);
            await Assert.That(view.Version).IsEqualTo(expected.Version);
            catalogue.AddRange(view.Requirements.Select(r => r.Id));
            BacklogPage page = view.Page ?? throw new InvalidOperationException("The read did not return a continuation.");
            if (page.Fragment is { } fragment)
            {
                await Assert.That(fragment.Offset).IsEqualTo((int)pieces.Length);
                pieces.Write(Convert.FromBase64String(fragment.Base64));
                if (pieces.Length == fragment.Length)
                {
                    captures.Add(JsonSerializer.Deserialize<Baseline>(pieces.ToArray(), ModuleContract.Json)!);
                    pieces.SetLength(0);
                }
            }

            cursor = page.Next;
            firstNext ??= cursor;
            await Assert.That(++reads).IsLessThan(20);
        }
        while (cursor is not null);

        await Assert.That(catalogue).IsEquivalentTo(ids);
        await Assert.That(captures.Count).IsEqualTo(2);
        await Assert.That(captures[0].Scope).IsEquivalentTo(expected.Plan.Baselines.Single().Scope);
        await Assert.That(captures[1].Scope).IsEquivalentTo(expected.CurrentScope.Single().Scope);
        await Assert.That(ConnectedIndexServer.FailureOf(await Read("invalid")).Kind).IsEqualTo("Validation");
        // Creating a sibling leaves the edit version unchanged but invalidates the directory in this review.
        await Save(v => new(Guid.NewGuid(), v, CreateBacklog: "Second"));
        await Assert.That((await service.ReadAsync(Workspace, cancellationToken)).Version).IsEqualTo(expected.Version);
        await Assert.That(ConnectedIndexServer.FailureOf(await Read(firstNext)).Kind).IsEqualTo("Conflict");
        string? beforeEdit = Data<BacklogView>(await Read(null)).Page!.Next;
        _ = await service.RequirementAsync(Workspace, new(Guid.NewGuid(), "NEW", "Review again"), cancellationToken);
        await Assert.That(ConnectedIndexServer.FailureOf(await Read(beforeEdit)).Kind).IsEqualTo("Conflict");
        await host.StopAsync(cancellationToken);
    }

    /// <summary>
    /// A large editing summary may be the only record. Its last fragment still has record offset zero.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-BLG01")]
    public async Task Connector_LargePlanWithoutDetails_KeepsTheLastSummaryFragment(CancellationToken cancellationToken)
    {
        string shared = Path.Combine(_directory.Path, "items.db");
        await Prepare(shared, cancellationToken);
        await using WebApplication host = Server(shared);
        await host.StartAsync(cancellationToken);
        using IServiceScope scope = host.Services.CreateScope();
        IBacklogOperations service = scope.ServiceProvider.GetRequiredService<IBacklogOperations>();
        string description = new('é', 4_000);
        for (int i = 0; i < 11; i++)
        {
            BacklogView current = await service.ReadAsync(Workspace, cancellationToken);
            string id = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _ = await service.SaveAsync(Workspace, new(Guid.NewGuid(), current.Version,
                Item: new(id, "Proposal", Description: description, Source: description, Acceptance: description, Prerequisite: description)), cancellationToken);
        }

        using var transport = new HostTransport(new Loopback(new Uri(host.Urls.Single())), TimeSpan.FromSeconds(30));
        await using ServiceProvider client = ConnectedClient(transport);
        IBacklogOperations connector = client.GetRequiredKeyedService<IBacklogOperations>(BacklogStorage.Connected);
        BacklogView start = await connector.ReadPageAsync(Workspace, cancellationToken);
        await Assert.That(start.Page?.Fragment?.Section).IsEqualTo("edit");
        await Assert.That(start.Page?.Total).IsEqualTo(1);
        BacklogView complete = await connector.ReadAsync(Workspace, cancellationToken);
        await Assert.That(complete.Plan.Items.Length).IsEqualTo(11);
        await Assert.That(complete.Plan.Items[^1].Description).IsEqualTo(description);
        PlanReceipt saved = await connector.SaveAsync(Workspace, new(Guid.NewGuid(), complete.Version,
            Item: new("last", "Next proposal")), cancellationToken);
        await Assert.That(saved.Revision).IsEqualTo(12L);
        await host.StopAsync(cancellationToken);
    }

    /// <summary>
    /// A continuation cannot renew the time used by the first page. Caller cancellation still keeps the caller's token.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-BLG01")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Connector_SecondPageInterrupted_StopsTheWholeRead(bool callerStops, CancellationToken cancellationToken)
    {
        var clock = new FakeTimeProvider();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var summary = new BacklogView(Workspace, "version", Plan.Empty, [], [], [], [], [], Workspace,
            [new(Workspace, "Main")], new("review", 0, 3, "review.1.0", null));
        ScriptedHost remote = new ScriptedHost()
            .Answer((_, _) =>
            {
                clock.Advance(TimeSpan.FromSeconds(80));
                return Task.FromResult(ScriptedHost.Response(200, JsonSerializer.SerializeToUtf8Bytes(summary, ModuleContract.Json), "application/json"));
            })
            .Answer((_, token) =>
            {
                if (callerStops)
                {
                    caller.Cancel();
                }
                else
                {
                    clock.Advance(TimeSpan.FromSeconds(20));
                }

                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("The second page started a fresh read budget.");
            });
        using var transport = new HostTransport(remote, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedClient(transport, clock);
        IBacklogOperations connector = client.GetRequiredKeyedService<IBacklogOperations>(BacklogStorage.Connected);

        if (callerStops)
        {
            OperationCanceledException? error = await Assert.That(() => connector.ReadAsync(Workspace, caller.Token))
                .ThrowsExactly<OperationCanceledException>();
            await Assert.That(error!.CancellationToken).IsEqualTo(caller.Token);
        }
        else
        {
            BacklogStorageException? error = await Assert.That(() => connector.ReadAsync(Workspace, caller.Token))
                .ThrowsExactly<BacklogStorageException>();
            await Assert.That(error!.OutcomeUnknown).IsFalse();
            await Assert.That(error.Message).Contains("took too long");
        }

        await Assert.That(remote.Requests.Count).IsEqualTo(2);
    }

    /// <summary>
    /// A connector must reject interrupted or redirected sequences before exposing a partial edit version.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-BLG01")]
    [Arguments("missing")]
    [Arguments("repeat")]
    [Arguments("different")]
    [Arguments("overlap")]
    public async Task Connector_InconsistentPages_RejectsTheRead(string fault, CancellationToken cancellationToken)
    {
        var summary = new BacklogView(Workspace, "version", Plan.Empty, [], [], [], [], [], Workspace,
            [new(Workspace, "Main")], new("review", 0, 2, "review.1.0", null));
        BacklogView detail = summary with
        {
            Backlogs = [],
            Requirements = [new("R1", "Export", "v1")],
            Page = new("review", 1, 2, null, null)
        };
        BacklogView bad = fault switch
        {
            "missing" => summary with { Page = null },
            "repeat" => summary,
            "different" => detail with { Version = "another" },
            "overlap" => detail with { Plan = Plan.Empty with { Milestones = [new("m", "New")] } },
            _ => throw new ArgumentOutOfRangeException(nameof(fault))
        };
        ScriptedHost remote = new ScriptedHost()
            .Answer(200, JsonSerializer.Serialize(summary, ModuleContract.Json))
            .Answer(200, JsonSerializer.Serialize(bad, ModuleContract.Json));
        using var transport = new HostTransport(remote, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedClient(transport);
        IBacklogOperations connector = client.GetRequiredKeyedService<IBacklogOperations>(BacklogStorage.Connected);

        await Assert.That(() => connector.ReadAsync(Workspace, cancellationToken)).ThrowsExactly<BacklogStorageException>();
        await Assert.That(remote.AnswersLeft).IsEqualTo(0);
    }

    /// <summary>
    /// Private plans need the shared catalogue even when Designer is absent from the module selection.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-catalogue-startup")]
    public async Task BacklogAlone_RequiresTheMappedWordingColumns(CancellationToken cancellationToken)
    {
        await Prepare(Local, cancellationToken);
        BacklogModule module = LocalBacklogModule.Create(Local, LocalDesignerModule.AddCatalogue);
        var services = new ServiceCollection();
        module.ConfigureServices(services);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await module.InitializeAsync(provider, cancellationToken);

        await using (EpicDbContext database = EpicDbContextFactory.Create(Local))
        {
            await database.Database.ExecuteSqlRawAsync("ALTER TABLE DesignerRequirements RENAME COLUMN Description TO Missing", cancellationToken);
        }

        await Assert.That(() => module.InitializeAsync(provider, cancellationToken).AsTask()).ThrowsExactly<SqliteSchemaException>();
    }

    /// <summary>
    /// A signed-in change, replay and judgement all stay on the selected installation.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-BLG01")]
    [EpicRequirement("backlog-wire")]
    public async Task ConnectedTools_KeepPlansSeparateAndPreserveReviewHistory(CancellationToken cancellationToken)
    {
        string shared = Path.Combine(_directory.Path, "shared.db");
        await Prepare(shared, cancellationToken);
        await Prepare(Local, cancellationToken);
        await using WebApplication host = Server(shared);
        await host.StartAsync(cancellationToken);
        using var transport = new HostTransport(new Loopback(new Uri(host.Urls.Single())), TimeSpan.FromSeconds(30));
        Task<CallToolResult> Call(string tool, object args) => Invoke(transport, tool, args, cancellationToken);
        async Task<BacklogView> Read(string storage = "connected") =>
            Data<BacklogView>(await Call("backlog_read", new { storage, workspaceId = Workspace }));
        Task<CallToolResult> Change(PlanChange change) =>
            Call("backlog_change", new { storage = "connected", workspaceId = Workspace, change });

        CallToolResult catalog = await Call("backlog_catalog", new { });
        await WebPayload.MatchAsync("backlog_catalog", "connected", catalog, cancellationToken);
        await Assert.That(Data<BacklogCatalog>(catalog).Workspaces.Single().Id).IsEqualTo(Workspace);
        await Assert.That(catalog.StructuredContent!.Value.GetProperty("storage").GetString()).IsEqualTo("connected");
        BacklogView start = await Read();
        var first = new PlanChange(new Guid("10000000-0000-0000-0000-000000000022"), start.Version, Milestone: new("m1", "Pilot"));
        CallToolResult changed = await Change(first);
        await WebPayload.MatchAsync("backlog_change", "connected", changed, cancellationToken);
        PlanReceipt saved = Data<PlanReceipt>(changed);
        await Assert.That(Data<PlanReceipt>(await Change(first))).IsEqualTo(saved);
        await Assert.That(ConnectedIndexServer.FailureOf(await Change(first with { OperationId = Guid.NewGuid() })).Kind).IsEqualTo("Conflict");
        await Assert.That(ConnectedIndexServer.FailureOf(await Change(first with { Milestone = new("m2", "Release") })).Kind).IsEqualTo("Conflict");

        var wording = new RequirementChange(new Guid("10000000-0000-0000-0000-000000000024"), "r1", "Retain the export");
        var target = new { storage = "connected", workspaceId = Workspace, requirement = wording };
        CallToolResult authored = await Call("backlog_requirement_save", target);
        await WebPayload.MatchAsync("backlog_requirement_save", "connected", authored, cancellationToken);
        RequirementReceipt receipt = Data<RequirementReceipt>(authored);
        await Assert.That((receipt.WorkspaceId, receipt.OperationId, receipt.SubmittedId)).IsEqualTo((Workspace, wording.OperationId, wording.Id));
        RequirementDetail requirement = receipt.Requirement;
        await Assert.That(requirement.Id).IsEqualTo("R1");
        async Task Save(Func<string, PlanChange> edit) => _ = Data<PlanReceipt>(await Change(edit((await Read()).Version)));
        await Save(v => new(Guid.NewGuid(), v, Gate: new("g1", "m1", "Review", "Export opens",
            [new("R1", "Explicit", true, "Agreement")])));
        await Save(v => new(Guid.NewGuid(), v, Test: new("t1", "g1", "Open export", "All rows present", "R1")));
        await Save(v => new(Guid.NewGuid(), v, Baseline: new("m1", "Agreed")));
        await Save(v => new(Guid.NewGuid(), v, Item: new("i1", "Check format", "Action", "Planned",
            MilestoneId: "m1", GateId: "g1", Blocking: true)));
        foreach ((string kind, string id) in new[] { ("Gate", "g1"), ("Requirement", "R1"), ("Test", "t1") })
        {
            await Save(v => new(Guid.NewGuid(), v, Evidence: new(id, "g1", kind, id, "Verification", "Verified", "Passed", "Run log", "Pilot")));
        }

        async Task<CallToolResult> Accept(string? gateId)
        {
            BacklogView view = await Read();
            var decision = new ReviewDecision(Guid.NewGuid(), view.Version, "m1", view.Readiness.Single(r => r.GateId == gateId).Scope,
                "Accepted", "Pilot approved", gateId);
            return await Call("backlog_decide", new { storage = "connected", workspaceId = Workspace, decision });
        }

        await Assert.That(ConnectedIndexServer.FailureOf(await Accept("g1")).Kind).IsEqualTo("Validation");
        BacklogItem item = (await Read()).Plan.Items.Single();
        await Save(v => new(Guid.NewGuid(), v, Item: item with { State = "Completed" }));
        _ = Data<PlanReceipt>(await Accept("g1"));
        CallToolResult approval = await Accept(null);
        await WebPayload.MatchAsync("backlog_decide", "connected", approval, cancellationToken,
            value => WebPayload.Normalize(value, new Dictionary<string, string>
            {
                [Data<PlanReceipt>(approval).OperationId.ToString("D")] = "10000000-0000-0000-0000-000000000023"
            }));
        CallToolResult snapshot = await Call("backlog_read", new { storage = "connected", workspaceId = Workspace });
        BacklogView approved = Data<BacklogView>(snapshot);
        await WebPayload.MatchAsync("backlog_read", "connected", snapshot, cancellationToken,
            value => WebPayload.Normalize(value, new Dictionary<string, string> { [approved.Version] = "version" }));
        await Assert.That(approved.Readiness.All(r => r.State == "Accepted")).IsTrue();
        await Assert.That(approved.Plan.Decisions.Last().Actor).IsEqualTo("reviewer");
        await Assert.That(approved.Plan.Baselines.Single().Scope.Length < approved.CurrentScope.Single().Scope.Length).IsTrue();

        _ = Data<RequirementReceipt>(await Call("backlog_requirement_save", new
        {
            storage = "connected",
            workspaceId = Workspace,
            requirement = new RequirementChange(Guid.NewGuid(), "R1", "Retain the full export", requirement.DescriptionVersion)
        }));
        BacklogView revised = await Read();
        await Assert.That(revised.Readiness.All(r => r.State == "Blocked")).IsTrue();
        await Assert.That(revised.Progress.Count(r => r.Verification == "Stale")).IsEqualTo(2);
        BacklogView local = await Read("local");
        await Assert.That((local.Plan.Revision, local.Requirements.Length)).IsEqualTo((0L, 0));
        var unicode = new RequirementChange(Guid.NewGuid(), "straße", "Keep the original address");
        RequirementReceipt savedAddress = Data<RequirementReceipt>(await Call("backlog_requirement_save", target with { requirement = unicode }));
        await Assert.That((savedAddress.SubmittedId, savedAddress.Requirement.Id)).IsEqualTo(("straße", "STRAßE"));
        await host.StopAsync(cancellationToken);
    }

    /// <summary>
    /// Another repository builds its adapter against these envelopes, so every optional member carries a value here.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-wire")]
    public async Task ConnectedTools_ReturnTheEnvelopesOfTheSharedPackage(CancellationToken cancellationToken)
    {
        string shared = Path.Combine(_directory.Path, "envelopes.db");
        await Prepare(shared, cancellationToken);
        await Prepare(Local, cancellationToken);
        await using WebApplication host = Server(shared, designer: true);
        await host.StartAsync(cancellationToken);
        IDesignerDefinitions definitions = host.Services.GetRequiredService<IDesignerDefinitions>();
        IDesignerProcesses processes = host.Services.GetRequiredService<IDesignerProcesses>();
        string domain = (await definitions.SaveDomainAsync(Workspace, null, new("Orders", "Track customer orders.", null, null, null, "Draft"), cancellationToken)).Id;
        _ = await processes.SaveScenarioAsync(new(Workspace, domain, "new-order", "New order",
            new("Acquire an order", new(["Customer exists"], []), new("Sales", "Customer requests a quote",
                ["Customer reference"], ["Read an incoming order"]), ["Order placed"], [], [], "Acquisition")), cancellationToken);
        using var transport = new HostTransport(new Loopback(new Uri(host.Urls.Single())), TimeSpan.FromSeconds(30));
        Task<CallToolResult> Call(string tool, object args) => Invoke(transport, tool, args, cancellationToken);
        Task<CallToolResult> Read() => Call("backlog_read", new { storage = "connected", workspaceId = Workspace });
        async Task<CallToolResult> Change(Func<Guid, string, PlanChange> edit, Guid? operation = null)
        {
            string version = Data<BacklogView>(await Read()).Version;
            CallToolResult result = await Call("backlog_change",
                new { storage = "connected", workspaceId = Workspace, change = edit(operation ?? Guid.NewGuid(), version) });
            _ = Data<PlanReceipt>(result);
            return result;
        }

        Task Match(string operation, CallToolResult result, params (string Generated, string Fixed)[] replacements) =>
            WebPayload.MatchPackageAsync("backlog", operation, result,
                replacements.ToDictionary(r => r.Generated, r => r.Fixed, StringComparer.Ordinal), cancellationToken);

        await Match("catalog", await Call("backlog_catalog", new { storage = "connected" }));
        await Match("requirement-save", await Call("backlog_requirement_save", new
        {
            storage = "connected",
            workspaceId = Workspace,
            requirement = new RequirementChange(new Guid("20000000-0000-0000-0000-000000000001"), "r1", "Retain the export")
        }));

        _ = await Change((id, version) => new(id, version, Milestone: new("m0", "Discovery")));
        await Match("change", await Change((id, version) => new(id, version,
            Milestone: new("m1", "Pilot", "2030-06-30", "Two teams export their orders", "Delivery", ["m0"])),
            new Guid("20000000-0000-0000-0000-000000000002")));
        _ = await Change((id, version) => new(id, version, Scenario: new("R1", domain, "new-order")));
        _ = await Change((id, version) => new(id, version, Gate: new("g1", "m1", "Review", "Export opens",
            [new("R1", "Explicit", true, "Agreement", "The pilot team depends on it")], "Quality")));
        _ = await Change((id, version) => new(id, version, Test: new("t1", "g1", "Open export", "All rows present", "R1", "EXP-1")));
        _ = await Change((id, version) => new(id, version, Baseline: new("m1", "Agreed")));
        _ = await Change((id, version) => new(id, version, Item: new("i1", "Choose a format", "Question", "Completed")));
        _ = await Change((id, version) => new(id, version, Item: new("i2", "Check format", "Work", "In progress",
            "Compare the columns", "m1", "g1", "Delivery", "2030-06-01", "High", true, ["R1"], ["i1"],
            "A sample of the old export", "The columns match", "Meeting notes")));
        _ = await Change((id, version) => new(id, version, Item: new("i3", "Print the export", State: "Superseded", SupersededBy: "i2")));
        _ = await Change((id, version) => new(id, version, Evidence: new("e1", "g1", "Requirement", "R1", "Implementation", "Implemented",
            "Export is built", "Pull request", "Development")));
        _ = await Change((id, version) => new(id, version, Evidence: new("e2", "g1", "Test", "t1", "Verification", "Verified",
            "All rows present", "Run log", "Pilot", "4f8a2c1", "2099-12-31", "2026-01-01")));
        _ = await Change((id, version) => new(id, version, CreateBacklog: "Mobile"), new Guid("20000000-0000-0000-0000-000000000003"));

        BacklogView review = Data<BacklogView>(await Read());
        var decision = new ReviewDecision(new Guid("20000000-0000-0000-0000-000000000004"), review.Version, "m1",
            review.Readiness.Single(r => r.GateId == "g1").Scope, "Rejected", "The export is incomplete", "g1");
        await Match("decide", await Call("backlog_decide", new { storage = "connected", workspaceId = Workspace, decision }));
        CallToolResult complete = await Read();
        await Match("read", complete, (Data<BacklogView>(complete).Version, "version"), (domain, "orders"));
        await host.StopAsync(cancellationToken);
    }

    /// <summary>
    /// A matching canonical ID does not prove that the reply belongs to this edit.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-BLG02")]
    [EpicRequirement("backlog-wire")]
    public async Task RequirementSave_RefusesReceiptsForAnotherEdit(CancellationToken cancellationToken)
    {
        var request = new RequirementChange(Guid.NewGuid(), "straße", "Keep the address");
        var receipt = new RequirementReceipt(Workspace, request.OperationId, request.Id, new("STRAßE", request.Description, "v2"));
        var remote = new ScriptedHost();
        foreach (RequirementReceipt mismatch in new[]
        {
            receipt with { WorkspaceId = Guid.NewGuid() },
            receipt with { OperationId = Guid.NewGuid() },
            receipt with { SubmittedId = "STRASSE" }
        })
        {
            remote.Answer(200, JsonSerializer.Serialize(mismatch, JsonSerializerOptions.Web));
        }

        using var transport = new HostTransport(remote, TimeSpan.FromSeconds(10));
        var args = new { workspaceId = Workspace, storage = "connected", requirement = request };
        for (int attempt = 0; attempt < 3; attempt++)
        {
            CallToolResult result = await Invoke(transport, "backlog_requirement_save", args, cancellationToken);
            await Assert.That(ConnectedIndexServer.FailureOf(result).Kind).IsEqualTo("OutcomeUnknown");
        }
    }

    /// <summary>
    /// A missing host feature, denied share and mismatched receipt must never become a local edit.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-BLG02")]
    public async Task ConnectedFailures_RefuseFallbackAndKeepUnknownOutcomes(CancellationToken cancellationToken)
    {
        ScriptedHost remote = new ScriptedHost().Answer(404).Answer(403).Answer(413).Answer(200, "{}");
        using var transport = new HostTransport(remote, TimeSpan.FromSeconds(10));
        var args = new { workspaceId = Workspace, storage = "connected", change = new PlanChange(Guid.NewGuid(), "v", new("one", "New idea")) };
        CallToolResult absent = await Invoke(transport, "backlog_catalog", new { }, cancellationToken);
        CallToolResult denied = await Invoke(transport, "backlog_change", args, cancellationToken, "workspace.read,workspace.write,backlog.read,backlog.write");
        CallToolResult refused = await Invoke(transport, "backlog_change", args, cancellationToken);
        CallToolResult oversized = await Invoke(transport, "backlog_change", args, cancellationToken);
        CallToolResult damaged = await Invoke(transport, "backlog_change", args, cancellationToken);
        await Assert.That(ConnectedIndexServer.FailureOf(absent).Kind).IsEqualTo("Unavailable");
        await Assert.That(ConnectedIndexServer.FailureOf(denied).Kind).IsEqualTo("Forbidden");
        await Assert.That(ConnectedIndexServer.FailureOf(refused).Kind).IsEqualTo("Forbidden");
        await Assert.That(ConnectedIndexServer.FailureOf(oversized).Kind).IsEqualTo("Validation");
        await Assert.That(ConnectedIndexServer.FailureOf(damaged).Kind).IsEqualTo("OutcomeUnknown");
        await Assert.That(remote.Requests.Count).IsEqualTo(4);
        await Assert.That(File.Exists(Local)).IsFalse();
    }

    /// <summary>
    /// Only an explicit pre-commit reply can make retry safe after a service outage.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-BLG02")]
    [Arguments("{\"code\":\"backlog.writeNotCommitted\"}", "application/json", "Unavailable")]
    [Arguments("{\"code\":\"backlog.writeNotCommitted\"}", "text/plain", "OutcomeUnknown")]
    [Arguments("{\"code\":\"busy\"}", "application/json", "OutcomeUnknown")]
    [Arguments("{\"code\":\"busy\",\"code\":\"backlog.writeNotCommitted\"}", "application/json", "OutcomeUnknown")]
    [Arguments("{", "application/json", "OutcomeUnknown")]
    [Arguments("", "application/json", "OutcomeUnknown")]
    public async Task ConnectedWrite_OnlyAnExplicitNonCommitCanBeRetried(string body, string mediaType, string expected,
        CancellationToken cancellationToken)
    {
        ScriptedHost remote = new ScriptedHost().Answer(503, body, mediaType);
        using var transport = new HostTransport(remote, TimeSpan.FromSeconds(10));
        var args = new { workspaceId = Workspace, storage = "connected", change = new PlanChange(Guid.NewGuid(), "v", new("one", "New idea")) };

        CallToolResult result = await Invoke(transport, "backlog_change", args, cancellationToken);

        await Assert.That(ConnectedIndexServer.FailureOf(result).Kind).IsEqualTo(expected);
        await Assert.That(remote.Requests.Count).IsEqualTo(1);
        await Assert.That(File.Exists(Local)).IsFalse();
    }

    /// <summary>
    /// An existing workspace retains its plan when another team starts an independent review.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-multiple-plans")]
    public async Task UpgradeAndCreate_KeepSeparateHistoriesInOneWorkspace(CancellationToken cancellationToken)
    {
        string path = Path.Combine(_directory.Path, "existing.db");
        var first = new PlanChange(Guid.NewGuid(), "initial", Milestone: new("m1", "Pilot"));
        // Simulate an original receipt from before the name and selection fields existed.
        byte[] request = JsonSerializer.SerializeToUtf8Bytes(new
        {
            first.OperationId,
            first.ExpectedVersion,
            first.Item,
            first.Milestone,
            first.Gate,
            first.Test,
            first.Evidence,
            first.Scenario,
            first.Baseline
        }, JsonSerializerOptions.Web);
        string fingerprint = Convert.ToHexStringLower(SHA256.HashData(request));
        await TestDatabase.CreateAsync(path, cancellationToken);
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            await db.GetService<IMigrator>().MigrateAsync("KeepEachPageInOneDossier", cancellationToken);
            await CatalogSeed.EnsureRepositoryAsync(path, cancellationToken: cancellationToken);
            string payload = """{"milestone":{"id":"m1","title":"Pilot"}}""";
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO BacklogRevisions (WorkspaceId, Sequence, OperationId, Fingerprint, Actor, RecordedAt, Payload)
                VALUES ({Workspace.ToString("D")}, 1, {first.OperationId.ToString("D")}, {fingerprint}, 'reviewer', 0, {payload})
                """, cancellationToken);
            await db.Database.MigrateAsync(cancellationToken);
        }

        await using WebApplication host = Server(path);
        await host.StartAsync(cancellationToken);
        using var transport = new HostTransport(new Loopback(new Uri(host.Urls.Single())), TimeSpan.FromSeconds(30));
        Task<CallToolResult> Read(Guid? backlogId = null) =>
            Invoke(transport, "backlog_read", new { storage = "connected", workspaceId = Workspace, backlogId }, cancellationToken);
        Task<CallToolResult> Change(PlanChange change) =>
            Invoke(transport, "backlog_change", new { storage = "connected", workspaceId = Workspace, change }, cancellationToken);

        BacklogView original = Data<BacklogView>(await Read());
        await Assert.That(original.Plan.Milestones.Single().Title).IsEqualTo("Pilot");
        await Assert.That(original.Plan.Revision).IsEqualTo(1L);
        await Assert.That(Data<PlanReceipt>(await Change(first))).IsEqualTo(new PlanReceipt(Workspace, first.OperationId, 1, Workspace));
        var second = Guid.NewGuid();
        var create = new PlanChange(second, original.Version, BacklogId: original.BacklogId, CreateBacklog: "  Mobile  ");
        PlanReceipt receipt = Data<PlanReceipt>(await Change(create));
        await Assert.That(receipt.BacklogId).IsEqualTo(second);
        BacklogView empty = Data<BacklogView>(await Read(second));
        await Assert.That(empty.Backlogs.Single(b => b.Id == second).Name).IsEqualTo("Mobile");
        await Assert.That(empty.Plan.Milestones.Length).IsEqualTo(0);
        await Assert.That(empty.Version).IsNotEqualTo(original.Version);
        await Assert.That(ConnectedIndexServer.FailureOf(await Read(Guid.NewGuid())).Kind).IsEqualTo("NotFound");
        await Assert.That(ConnectedIndexServer.FailureOf(await Change(create with
        {
            OperationId = Guid.NewGuid(),
            CreateBacklog = "MOBILE"
        })).Kind).IsEqualTo("Validation");
        foreach (string invalid in new[] { " ", "two\nlines", new string('a', 101) })
        {
            await Assert.That(ConnectedIndexServer.FailureOf(await Change(create with
            {
                OperationId = Guid.NewGuid(),
                CreateBacklog = invalid
            })).Kind).IsEqualTo("Validation");
        }

        var save = new PlanChange(Guid.NewGuid(), empty.Version, BacklogId: second, Milestone: new("m1", "Launch"));
        await Assert.That(ConnectedIndexServer.FailureOf(await Change(save with { BacklogId = original.BacklogId })).Kind).IsEqualTo("Conflict");
        _ = Data<PlanReceipt>(await Change(save));
        await Assert.That(ConnectedIndexServer.FailureOf(await Change(save with
        {
            BacklogId = original.BacklogId,
            ExpectedVersion = original.Version
        })).Kind).IsEqualTo("Conflict");

        BacklogView launch = Data<BacklogView>(await Read(second));
        var review = new ReviewDecision(Guid.NewGuid(), launch.Version, "m1", launch.Readiness.Single().Scope,
            "Rejected", "More work needed", BacklogId: second);
        _ = Data<PlanReceipt>(await Invoke(transport, "backlog_decide",
            new { storage = "connected", workspaceId = Workspace, decision = review }, cancellationToken));
        _ = Data<PlanReceipt>(await Change(new(Guid.NewGuid(), original.Version, BacklogId: original.BacklogId, RenameBacklog: "Desktop")));
        await Assert.That(Data<PlanReceipt>(await Change(create))).IsEqualTo(receipt);
        BacklogView desktop = Data<BacklogView>(await Read());
        await Assert.That(desktop.Backlogs.First().Name).IsEqualTo("Desktop");
        await Assert.That(desktop.Plan.Decisions.Length).IsEqualTo(0);
        await Assert.That(desktop.Plan.Milestones.Single().Title).IsEqualTo("Pilot");
        BacklogView mobile = Data<BacklogView>(await Read(second));
        await Assert.That(mobile.Plan.Milestones.Single().Title).IsEqualTo("Launch");
        await Assert.That(mobile.Plan.Decisions.Single().Outcome).IsEqualTo("Rejected");
        await host.StopAsync(cancellationToken);
    }

    private static async Task Prepare(string path, CancellationToken token)
    {
        await TestDatabase.CreateAsync(path, token);
        await CatalogSeed.EnsureRepositoryAsync(path, cancellationToken: token);
    }

    private ServiceProvider ConnectedClient(HostTransport transport, TimeProvider? clock = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(clock ?? TimeProvider.System);
        ConnectedIndex.Register(services, transport, new FixedHostTokens(ConnectedIndex.Token));
        LocalBacklogModule.Create(Local, LocalDesignerModule.AddCatalogue, ConnectedIndex.Settings).ConfigureServices(services);
        return services.BuildServiceProvider();
    }

    private Task<CallToolResult> Invoke(HostTransport transport, string name, object args, CancellationToken token, string? allowed = null)
    {
        BacklogModule module = LocalBacklogModule.Create(Local, LocalDesignerModule.AddCatalogue, ConnectedIndex.Settings);
        return RegisteredTools.InvokeAsync(module, services =>
        {
            ConnectedIndex.Register(services, transport, new FixedHostTokens(ConnectedIndex.Token));
            services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(allowed));
            services.AddSingleton<IWorkspaceCatalogQueryService>(new SqliteWorkspaceCatalogQueryService(Local));
            services.AddSingleton<IWorkspaceDirectory>(new SqliteWorkspaceCatalogQueryService(Local));
            module.ConfigureServices(services);
        }, name, args, token);
    }

    private static T Data<T>(CallToolResult result) =>
        result.StructuredContent is { } json ? json.GetProperty("data").Deserialize<T>(ModuleContract.Json)!
            : throw new InvalidOperationException(ConnectedIndexServer.MessageOf(result));

    private static WebApplication Server(string path, bool designer = false)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<IWorkspaceCatalogQueryService>(new SqliteWorkspaceCatalogQueryService(path));
        builder.Services.AddSingleton<IWorkspaceDirectory>(new SqliteWorkspaceCatalogQueryService(path));
        builder.Services.AddSingleton(TimeProvider.System);
        if (designer)
        {
            LocalDesignerModule.Create(path).ConfigureServices(builder.Services);
        }
        else
        {
            LocalDesignerModule.AddCatalogue(builder.Services, path);
        }
        builder.Services.AddBacklogPersistence(path);
        builder.Services.AddBacklogApi(_ => "reviewer");
        builder.Services.AddAuthorization(options =>
        {
            foreach (string policy in new[] { "backlog.read", "backlog.write", "backlog.decide", "designer.read", "designer.write" })
            {
                options.AddPolicy(policy, p => p.RequireAssertion(c => c.Resource is Microsoft.AspNetCore.Http.HttpContext http &&
                    http.Request.Headers.Authorization == "Bearer " + ConnectedIndex.Token));
            }
        });
        WebApplication app = builder.Build();
        app.UseAuthorization();
        app.MapBacklogApi();
        return app;
    }

    private sealed record PlanningCommand(bool Wording, DbConnection Connection, DbTransaction? Transaction);

    private sealed class PlanningTrace : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly string _path;
        private readonly Action<DbCommand> _observe;
        private readonly IDisposable _subscription;
        private readonly List<IDisposable> _listeners = [];

        /// <summary>
        /// EF publishes diagnostics process-wide. Only observe commands against this test database.
        /// </summary>
        internal PlanningTrace(string path, Action<DbCommand> observe)
        {
            _path = path;
            _observe = observe;
            _subscription = DiagnosticListener.AllListeners.Subscribe(this);
        }

        /// <inheritdoc />
        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == DbLoggerCategory.Name)
            {
                _listeners.Add(value.Subscribe(this));
            }
        }

        /// <inheritdoc />
        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value.Key == RelationalEventId.CommandExecuted.Name && value.Value is CommandExecutedEventData data
                && data.Command.Connection?.DataSource == _path)
            {
                _observe(data.Command);
            }
        }

        /// <inheritdoc />
        public void OnCompleted() { }

        /// <inheritdoc />
        public void OnError(Exception error) { }

        /// <inheritdoc />
        public void Dispose()
        {
            _subscription.Dispose();
            foreach (IDisposable listener in _listeners)
            {
                listener.Dispose();
            }
        }
    }

    private sealed class Loopback(Uri origin) : DelegatingHandler(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri requested = request.RequestUri!;
            request.RequestUri = new Uri(origin, requested.PathAndQuery);
            try
            {
                return await base.SendAsync(request, cancellationToken);
            }
            finally
            {
                request.RequestUri = requested;
            }
        }
    }
}
