using System.Diagnostics;
using ModelContextProtocol.Protocol;
using Observation = Epic.Reviews.Live.Observation;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Epic.Backlog;
using Epic.Backlog.Domain;
using Epic.ContractTests.LocalCopy;
using Epic.Infra.Hosted.Http;
using Epic.Mcp;
using Epic.Modules.Reviews;
using Epic.Modules.Reviews.Live;
using Epic.Modules.Workspace;
using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Live;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>Exercise real Git, the provider adapter, sign-in transport and the migrated SQLite database together.</summary>
[Property("Boundary", "Contract")]
[Timeout(90_000)]
public sealed class LiveReviewTests
{
    /// <summary>CLI calls must have separate sessions, attribution and no delegated tools.</summary>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task IsolatedCodexTurn(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ProcessStartInfo info = CodexReview.StartInfo("codex", "review-model", "isolated", "answer.json");
        await Assert.That(info.ArgumentList.Contains("--ephemeral") && info.ArgumentList.Contains("--ignore-user-config")
            && info.ArgumentList.Contains("read-only") && info.ArgumentList.Contains("review-model")
            && info.RedirectStandardInput && !info.Environment.ContainsKey("OPENAI_API_KEY")).IsTrue();
        const string events = """
            {"type":"thread.started","thread_id":"first"}
            {"type":"turn.started"}
            {"type":"item.completed","item":{"type":"agent_message","text":"answer"}}
            {"type":"turn.completed"}
            """;
        await Assert.That(CodexReview.Parse(events, "review-model")).IsEqualTo(("codex:first", "review-model", "answer"));
        await Assert.That(() => CodexReview.Parse(events.Replace("agent_message", "command_execution", StringComparison.Ordinal), "review-model"))
            .Throws<ReviewValidationException>();
        await Assert.That(() => CodexReview.Parse(events.Replace("turn.completed", "turn.failed", StringComparison.Ordinal), "review-model"))
            .Throws<ReviewValidationException>();
        await Assert.That(() => CodexReview.Parse("", "review-model")).Throws<ReviewValidationException>();
        using var missing = new ReviewAgent(new HttpClient(), "synthetic", "model", "relative");
        await Assert.That(missing.Available).IsFalse();
    }

    /// <summary>Dirty verification creates no proof. A successful one needs a separate, exact approval.</summary>
    [Test]
    [EpicRequirement("connected-review-execution")]
    [Arguments(false, "confirmed")]
    [Arguments(true, "confirmed")]
    [Arguments(false, "refuted")]
    [Arguments(false, "inconclusive")]
    [Arguments(false, "none")]
    [Arguments(false, "self")]
    public async Task PrivateChecksAndPromotion(bool dirty, string outcome, CancellationToken cancellationToken)
    {
        using var temp = new TemporaryDirectory();
        string database = Path.Combine(temp.Path, "epic.db");
        await TestDatabase.CreateAsync(database, cancellationToken);
        string folder = Directory.CreateDirectory(Path.Combine(temp.Path, "source")).FullName;
        await GitAsync(folder, cancellationToken, "init", "-b", "main");
        await GitAsync(folder, cancellationToken, "remote", "add", "origin", "https://example.test/team/source.git");
        await File.WriteAllTextAsync(Path.Combine(folder, "Rules.cs"), "bool Allow(bool dispatched) => true;\r\n", cancellationToken);
        await GitAsync(folder, cancellationToken, "add", "Rules.cs");
        await GitAsync(folder, cancellationToken, "-c", "user.name=Review", "-c", "user.email=review@example.test", "commit", "-m", "Seed");
        MakeGitObjectsWritable(folder);

        await using ServiceProvider services = new ServiceCollection().AddReviewsPersistence(database).BuildServiceProvider();
        ScanJournal journal = services.GetRequiredService<ScanJournal>();
        var local = Guid.NewGuid();
        var repository = Guid.NewGuid();
        var scanId = Guid.NewGuid();
        var api = new TestApi();
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        var host = new ReviewHost(new HostConnection(ConnectedIndex.Settings, transport, new PersonOnThisPc()), ConnectedIndex.Settings);
        using var device = new ReviewDevice(ECDsa.Create(ECCurve.NamedCurves.nistP256));
        var model = new Responses(dirty ? folder : null, outcome);
        using var agent = new ReviewAgent(new HttpClient(model), "test", "review-model");
        var checkout = new ReviewCheckout(new Assignment(new(local, "Workspace", repository, "Source", null, folder)));
        var live = new LiveReviews(host, device, new ReviewSources(services), checkout, journal, agent);
        var draft = new LiveCommand("preview", scanId, RepositoryId: repository, Question: "Can a dispatched order be cancelled?",
            Checks: ["Main path", "Exceptions"], Files: ["Rules.cs"]);
        LiveResult preview = await live.ExecuteAsync(local, draft, cancellationToken);
        LiveCommand queue = draft with { Action = "queue", Digest = preview.Preview!.Manifest.Digest };
        await Assert.That(async () => await live.ExecuteAsync(local, queue with { Question = "Changed" }, cancellationToken))
            .Throws<ReviewValidationException>();
        await live.ExecuteAsync(local, queue, cancellationToken);
        await live.ExecuteAsync(local, queue, cancellationToken);
        ReviewScan scan;
        do
        {
            await Task.Delay(50, cancellationToken);
            scan = (await live.ExecuteAsync(local, new("read"), cancellationToken)).Scans!.Single();
        }
        while (scan.Step.Phase is not ("Completed" or "Failed"));

        bool flagged = outcome != "none";
        bool proof = flagged && outcome != "self" && !dirty;
        await Assert.That(model.Calls).IsEqualTo(flagged ? 3 : 2);
        await Assert.That(scan.Intent.Question).IsEqualTo(draft.Question!);
        await Assert.That(scan.Timing?.Running >= scan.QueuedAt && scan.Timing?.Ended >= scan.Timing?.Running).IsTrue();
        await Assert.That(scan.Timing?.Verifying != null).IsEqualTo(flagged);
        if (flagged)
        {
            await Assert.That(scan.Timing!.Verifying >= scan.Timing.Running && scan.Timing.Verifying <= scan.Timing.Ended).IsTrue();
        }
        await Assert.That(scan.Assignments.Count(a => a?.Verdict == "flag")).IsEqualTo(flagged ? 1 : 0);
        await Assert.That(api.Promotions).IsEqualTo(0);
        await Assert.That(api.Leaked).IsFalse();
        await Assert.That(scan.Verification != null).IsEqualTo(proof);
        await Assert.That(scan.Finding != null).IsEqualTo(proof && outcome == "confirmed");
        using var db = new SqliteConnection($"Data Source={database}");
        await db.OpenAsync(cancellationToken);
        using SqliteCommand count = db.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM ReviewVerificationRuns";
        await Assert.That((long)(await count.ExecuteScalarAsync(cancellationToken))!).IsEqualTo(proof ? 1L : 0L);
        if (dirty)
        {
            await Assert.That(scan.Step.Phase).IsEqualTo("Failed");
            await Assert.That(async () => await live.ExecuteAsync(local, draft, cancellationToken)).Throws<ReviewValidationException>();
            return;
        }

        if (outcome != "confirmed")
        {
            await Assert.That(scan.Step.Phase).IsEqualTo(outcome == "self" ? "Failed" : "Completed");
            if (proof)
            {
                await Assert.That(scan.Verification!.Result.Verdict).IsEqualTo(outcome);
            }

            await Assert.That(async () => await live.ExecuteAsync(local, new("publish", scanId), cancellationToken))
                .Throws<ReviewValidationException>();
            await Assert.That(api.Promotions).IsEqualTo(0);
            return;
        }

        await Assert.That(scan.Verification!.Result.Model).IsEqualTo("resolved-model");
        await Assert.That(scan.Verification.Head).IsEqualTo(scan.Manifest.Head);
        await Assert.That(scan.Verification.Branch).IsEqualTo("main");
        await Assert.That(async () => await live.ExecuteAsync(local, new("publish", scanId, Digest: "changed"), cancellationToken))
            .Throws<ReviewValidationException>();
        var publish = new LiveCommand("publish", scanId, Digest: scan.Step.ProjectionHash);
        await live.ExecuteAsync(local, publish, cancellationToken);
        LiveResult repeated = await live.ExecuteAsync(local, publish, cancellationToken);
        await Assert.That(repeated.Scans!.Single().PublishedAt.HasValue).IsTrue();
        await Assert.That(api.Promotions).IsEqualTo(1);
        var excerpt = new LiveCommand("excerpt", scanId, Digest: scan.Finding!.ProofHash);
        await Assert.That(async () => await live.ExecuteAsync(local, excerpt with { Digest = "other" }, cancellationToken))
            .Throws<ReviewValidationException>();
        await File.WriteAllTextAsync(Path.Combine(folder, "Rules.cs"), "changed since verification\r\n", cancellationToken);
        LiveResult localResult = await live.ExecuteAsync(local, excerpt, cancellationToken);
        await Assert.That(localResult.Excerpt!.Lines.Single()).IsEqualTo("bool Allow(bool dispatched) => true;");
        await Assert.That(localResult.Excerpt.FirstLine).IsEqualTo(1);
        await Assert.That(localResult.Excerpt.Line).IsEqualTo(1);
        await Assert.That(localResult.Scans).IsNull();
        await Assert.That(localResult.Shared).IsNull();
        await Assert.That(api.Leaked).IsFalse();
        await GitAsync(folder, cancellationToken, "restore", "--", "Rules.cs");
        LiveResult rerun = await live.ExecuteAsync(local, draft with { ScanId = Guid.NewGuid(), ParentId = scanId, Question = "Changed" }, cancellationToken);
        await Assert.That(rerun.Preview!.Manifest.ParentId).IsEqualTo(scanId);
        await Assert.That(rerun.Preview.Intent.Question).IsEqualTo("Changed");

        await File.WriteAllTextAsync(Path.Combine(folder, "Rules.cs"), "first\r\nsecond\r\nthird\r\nchanged after promotion\r\nfifth\r\nsixth\r\nlast\r\n", cancellationToken);
        await GitAsync(folder, cancellationToken, "-c", "user.name=Review", "-c", "user.email=review@example.test", "commit", "-am", "New head");
        MakeGitObjectsWritable(folder);
        await Assert.That(await checkout.ExcerptAsync(local, scan.Finding with { Location = "Rules.cs:999" }, cancellationToken)).IsNull();
        await Assert.That(await checkout.ExcerptAsync(local, scan.Finding with { Location = "../Rules.cs:1" }, cancellationToken)).IsNull();
        SourceTree newer = await checkout.CaptureAsync(local, repository, ["Rules.cs"], cancellationToken);
        ReviewExcerpt? middle = await checkout.ExcerptAsync(local, scan.Finding with { Head = newer.Head, Location = "Rules.cs:4" }, cancellationToken);
        await Assert.That(middle!.FirstLine).IsEqualTo(2);
        await Assert.That(middle.Line).IsEqualTo(4);
        await Assert.That(string.Join("|", middle.Lines)).IsEqualTo("second|third|changed after promotion|fifth|sixth");
        api.Reader = "another member";
        LiveResult sharedResult = await live.ExecuteAsync(local, excerpt, cancellationToken);
        await Assert.That(sharedResult.Excerpt!.Lines.Single()).IsEqualTo("bool Allow(bool dispatched) => true;");
        await Assert.That(sharedResult.Scans).IsNull();
        await Assert.That(sharedResult.Account.Owner).IsEqualTo(api.Reader);
        await GitAsync(folder, cancellationToken, "remote", "set-url", "origin", "https://example.test/other/repo.git");
        await Assert.That((await live.ExecuteAsync(local, excerpt, cancellationToken)).Excerpt).IsNull();
        await Assert.That(api.Promotions).IsEqualTo(1);
        await Assert.That(model.Calls).IsEqualTo(3);
    }

    /// <summary>Live tools are registered only for a connected app.</summary>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task AppOnlyTools(CancellationToken cancellationToken)
    {
        var module = new ReviewsModule(NoDatabase.Path, ConnectedIndex.Settings);
        module.AttachToApp(WorkspaceModule.AppUri);
        IReadOnlyList<ModelContextProtocol.Protocol.Tool> tools = await ToolSurface.ListAsync(module, cancellationToken: cancellationToken);
        await Assert.That(tools.Count(x => x.Name.StartsWith("reviews_live_", StringComparison.Ordinal))).IsEqualTo(2);
    }

    private static void MakeGitObjectsWritable(string folder)
    {
        foreach (string file in Directory.EnumerateFiles(Path.Combine(folder, ".git", "objects"), "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }
    }

    private static async Task GitAsync(string folder, CancellationToken token, params string[] args)
    {
        ProcessStartInfo start = new("git") { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true };
        foreach (string value in args)
        {
            start.ArgumentList.Add(value);
        }

        using Process process = Process.Start(start)!;
        await process.WaitForExitAsync(token);
        await Assert.That(process.ExitCode).IsEqualTo(0);
    }

    /// <summary>Capture both app replies through the real MCP serializer so the browser consumes their exact shape.</summary>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task WireReplies(CancellationToken cancellationToken)
    {
        using var temp = new TemporaryDirectory();
        string database = Path.Combine(temp.Path, "epic.db");
        await TestDatabase.CreateAsync(database, cancellationToken);
        await using ServiceProvider services = new ServiceCollection().AddReviewsPersistence(database).BuildServiceProvider();
        ScanJournal journal = services.GetRequiredService<ScanJournal>();
        var local = new Guid("10000000-0000-0000-0000-000000000001");
        var repository = new Guid("20000000-0000-0000-0000-000000000002");
        var scanId = new Guid("30000000-0000-0000-0000-000000000003");
        using var transport = new HostTransport(new TestApi(), TimeSpan.FromSeconds(15));
        var host = new ReviewHost(new HostConnection(ConnectedIndex.Settings, transport, new PersonOnThisPc()), ConnectedIndex.Settings);
        using var device = new ReviewDevice(ECDsa.Create(ECCurve.NamedCurves.nistP256));
        using var agent = new ReviewAgent(new HttpClient(new Responses(null)), "test", "review-model");
        var checkout = new ReviewCheckout(new Assignment(new(local, "Workspace", repository, "Orders", null, temp.Path)));
        var live = new LiveReviews(host, device, new ReviewSources(services), checkout, journal, agent);
        ReviewAccount account = await host.AccountAsync(cancellationToken);
        var module = new ReviewsModule(database, ConnectedIndex.Settings);
        module.AttachToApp(WorkspaceModule.AppUri);
        async Task Capture(string tool, string action, string scenario)
        {
            CallToolResult actual = await RegisteredTools.InvokeAsync(module, collection =>
            {
                collection.AddSingleton(live);
                collection.AddSingleton<ICapabilityAuthorization>(new Allowed());
            }, tool, new { workspaceId = local, request = new { action, scanId } }, cancellationToken);
            await WebPayload.MatchAsync(tool, scenario, actual, cancellationToken);
        }

        await Capture("reviews_live_read", "read", "empty");
        var at = new DateTimeOffset(2026, 12, 15, 14, 0, 0, TimeSpan.Zero);
        var manifest = new ScanManifest(scanId, null, new string('A', 64), "main", new string('a', 40), new string('D', 64), agent.Model, 2, "test");
        var intent = new ReviewIntent("Can a dispatched order be cancelled?", ["Trace checkout", "Check batch exceptions"], ["Rules.cs"],
            [new("Designer", "sales/orders", "1", "Order cancellation", "Role: Support. Trigger: Cancel. Expected: Preserve dispatched orders.")]);
        var first = new Observation("first", agent.Model, at, at.AddSeconds(12), "flag", "Dispatch is ignored", "Cancellation after dispatch", "Rules.cs", 1, "No state guard.", "");
        Observation second = first with { ResponseId = "second", Finished = at.AddSeconds(7), Verdict = "none", Title = "Batch path checked" };
        var scan = new ReviewScan(local, repository, account, manifest, intent, at, new(3, "Investigating", 2), [first, second]);
        string scope = host.Scope(account, local);
        journal.Append(scope, scan, 0);
        scan = (scan with { Step = new(4, "Verifying", 2) }).Verify(new(scan.FlagId(0), "main", manifest.Head, "tree", "input",
            first with { ResponseId = "third", Started = at.AddSeconds(12), Finished = at.AddSeconds(22), Verdict = "confirmed", Control = "Pending orders can still be cancelled." }));
        SharedReview finding = scan.Finding! with { FindingId = new Guid("40000000-0000-0000-0000-000000000004") };
        journal.Append(scope, scan with { Finding = finding, Step = new(5, "Completed", 2, ReviewScan.Hash(finding)) });
        await Capture("reviews_live_apply", "stop", "completed");
    }

    private sealed class Allowed : ICapabilityAuthorization
    {
        /// <inheritdoc />
        public bool Allows(string action) => true;

        /// <inheritdoc />
        public void Demand(string action) { }
    }

    /// <summary>Linked expectations come from the connected plan, including wording outside any scenario.</summary>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task LiveReview_ResolvesConnectedObligations(CancellationToken cancellationToken)
    {
        var workspace = Guid.NewGuid();
        await using ServiceProvider services = new ServiceCollection()
            .AddKeyedSingleton<IBacklogOperations>(BacklogStorage.Connected, new Expectations(workspace)).BuildServiceProvider();
        var sources = new ReviewSources(services);
        ContextPin[] choices = await sources.ResolveAsync("Backlog", Guid.NewGuid(), workspace, cancellationToken);
        ContextPin[] pins = await sources.ResolveAsync("Backlog", Guid.NewGuid(), workspace, cancellationToken, [.. choices.Select(x => x.Key)]);
        await Assert.That(pins.Select(x => x.Text)).IsEquivalentTo(["Orders stay valid", "Complete dispatch", "Guard cancellation", "Dispatch wins"]);
        await Assert.That(pins.Single(x => x.Key.StartsWith("requirement/", StringComparison.Ordinal)).Revision).IsEqualTo("wording");
    }

    private sealed class Expectations(Guid workspace) : IBacklogOperations
    {
        /// <inheritdoc />
        public Task<BacklogView> ReadAsync(Guid workspaceId, CancellationToken cancellationToken, Guid? backlogId = null)
        {
            if (workspaceId != workspace)
            {
                throw new BacklogNotFoundException();
            }

            Plan plan = Plan.Empty with { Milestones = [new("m", "Ship", Outcome: "Complete dispatch")],
                Gates = [new("g", "m", "Orders", "Guard cancellation")], Tests = [new("t", "g", "Race", "Dispatch wins")] };
            return Task.FromResult(new BacklogView(workspace, "version", plan, [new("r", "Orders stay valid", "wording")],
                [], [], [], [], workspace, [new(workspace, "Pilot")]));
        }

        /// <inheritdoc />
        public Task<BacklogCatalog> CatalogAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<PlanReceipt> SaveAsync(Guid workspaceId, PlanChange change, CancellationToken cancellationToken) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<PlanReceipt> DecideAsync(Guid workspaceId, ReviewDecision decision, CancellationToken cancellationToken) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<RequirementReceipt> RequirementAsync(Guid workspaceId, RequirementChange requirement, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Assignment(RepositoryCheckout item) : IWorkspaceRepositoryAssignments
    {
        /// <inheritdoc />
        public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default)
            => workspaceId == item.WorkspaceId ? [item] : [];
    }

    private sealed class TestApi : HttpMessageHandler
    {
        private readonly ReviewAccount _account = new(new Guid("50000000-0000-0000-0000-000000000005"), "owner");
        private Guid _id;
        private PublishedReview? _published;

        /// <summary>A second member cannot read the first member's journal.</summary>
        internal string Reader { get; set; } = "owner";

        /// <summary>Approval is the only request allowed to contain a Finding.</summary>
        internal int Promotions { get; private set; }

        /// <summary>No source or private evidence belongs in a queue or progress message.</summary>
        internal bool Leaked { get; private set; }

        /// <inheritdoc />
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path == "/api/reviews/v1/catalog")
            {
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(_account with { Owner = Reader }) };
            }

            string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            ScanStep step;
            if (path.EndsWith("/findings", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Get)
                {
                    return new(HttpStatusCode.OK) { Content = JsonContent.Create(_published == null ? Array.Empty<PublishedReview>() : new[] { _published }) };
                }

                Approval approval = JsonSerializer.Deserialize<Approval>(body, JsonSerializerOptions.Web)!;
                _published = new(approval.Finding, DateTimeOffset.UtcNow);
                Leaked |= body.Contains("bool Allow", StringComparison.Ordinal) || body.Contains("True for dispatched", StringComparison.Ordinal);
                Promotions++;
                step = new(6, "Published", 2);
            }
            else
            {
                Leaked |= body.Contains("Rules.cs", StringComparison.Ordinal) || body.Contains("dispatched", StringComparison.Ordinal);
                if (path.EndsWith("/scans", StringComparison.Ordinal))
                {
                    _id = JsonSerializer.Deserialize<ScanManifest>(body, JsonSerializerOptions.Web)!.ScanId;
                    step = new(0, "Queued", 0);
                }
                else
                {
                    step = JsonSerializer.Deserialize<ScanStep>(body, JsonSerializerOptions.Web)!;
                }
            }

            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new ReviewReceipt(_id, _account.Owner, DateTimeOffset.UtcNow, step)) };
        }
    }

    private sealed class Responses(string? dirty, string outcome = "confirmed") : HttpMessageHandler
    {
        private readonly TaskCompletionSource _parallel = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        /// <summary>The duplicate queue request must not cost any more invocations.</summary>
        internal int Calls => _calls;

        /// <inheritdoc />
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            int number = Interlocked.Increment(ref _calls);
            if (number == 2)
            {
                _parallel.SetResult();
            }

            await _parallel.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            if (number == 3 && dirty != null)
            {
                await File.WriteAllTextAsync(Path.Combine(dirty, "untracked.txt"), "changed\r\n", cancellationToken);
            }

            string verdict = number switch { 1 when outcome != "none" => "flag", 1 or 2 => "none", _ => outcome == "self" ? "confirmed" : outcome };
            int identity = number == 3 && outcome == "self" ? 1 : number;
            string text = JsonSerializer.Serialize(new { verdict, title = "Dispatch is ignored", impact = "Cancelled after dispatch",
                file = "Rules.cs", line = 1, evidence = "True for dispatched", control = "True for pending" });
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { status = "completed", id = "response-" + identity, model = "resolved-model",
                    output = new[] { new { type = "message", content = new[] { new { type = "output_text", text } } } } })
            };
        }
    }
}
