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
using Epic.Infra.Sqlite;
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
using Epic.Database.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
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
            && info.RedirectStandardInput && !info.Environment.ContainsKey("OPENAI_API_KEY")
            && !info.Environment.Keys.Any(name => name.StartsWith("EPIC_", StringComparison.OrdinalIgnoreCase))).IsTrue();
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

    /// <summary>The migration retains the earlier foreign key chain and remains repeatable.</summary>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task EarlierProofSurvivesUpgrade(CancellationToken cancellationToken)
    {
        using var temp = new TemporaryDirectory();
        string database = Path.Combine(temp.Path, "historical.db");
        await TestDatabase.CreateAsync(database, cancellationToken);
        await using (EpicDbContext context = EpicDbContextFactory.Create(database))
        {
            await context.GetService<IMigrator>().MigrateAsync("ConnectedReviewScans", cancellationToken);
        }

        using var db = new SqliteConnection($"Data Source={database};Pooling=False;Foreign Keys=True");
        await db.OpenAsync(cancellationToken);
        using SqliteCommand sql = db.CreateCommand();
        sql.CommandText = """
            INSERT INTO ReviewScans VALUES ('scan', 3, 'scope', 1, 'checkpoint');
            INSERT INTO ReviewScanFlags VALUES ('scan', 'flag', 3, 'claim');
            INSERT INTO ReviewVerificationRuns VALUES ('scan', 'flag', 'head', 'branch', 'actor', 'model', 2, 'proof');
            INSERT INTO ReviewScanFindings VALUES ('finding', 'scan', 'flag', 'original');
            """;
        await sql.ExecuteNonQueryAsync(cancellationToken);
        await db.CloseAsync();
        await Epic.Database.Migrations.EpicDatabaseMigrator.ApplyAsync(database, cancellationToken);
        await Epic.Database.Migrations.EpicDatabaseMigrator.ApplyAsync(database, cancellationToken);
        await db.OpenAsync(cancellationToken);
        sql.CommandText = """
            SELECT f.Payload || ':' || p.Payload FROM ReviewScanFindings AS f JOIN ReviewVerificationRuns AS p
                USING (ScanId, FlagId, RequestId)
            """;
        await Assert.That(await sql.ExecuteScalarAsync(cancellationToken)).IsEqualTo("original:proof");
        await ReviewsPersistence.VerifySchemaAsync(database, cancellationToken);
        sql.CommandText = "UPDATE __EFMigrationsHistory SET MigrationId = 'withheld' WHERE MigrationId = '20261216000317_FlagVerificationHistory'";
        await sql.ExecuteNonQueryAsync(cancellationToken);
        await Assert.That(() => ReviewsPersistence.VerifySchemaAsync(database, cancellationToken).AsTask()).Throws<SqliteSchemaException>();
        sql.CommandText = "UPDATE __EFMigrationsHistory SET MigrationId = '20261216000317_FlagVerificationHistory' WHERE MigrationId = 'withheld'";
        await sql.ExecuteNonQueryAsync(cancellationToken);
        sql.CommandText = "PRAGMA foreign_key_check";
        await Assert.That(await sql.ExecuteScalarAsync(cancellationToken)).IsNull();
        sql.CommandText = "INSERT INTO ReviewFlagActions VALUES ('scan', 'request', 'flag', 'revision', 'actor', 'Refused', 3, 'action')";
        await sql.ExecuteNonQueryAsync(cancellationToken);
        await db.CloseAsync();
        await using EpicDbContext rollback = EpicDbContextFactory.Create(database);
        await Assert.That(() => rollback.GetService<IMigrator>().MigrateAsync("ConnectedReviewScans", cancellationToken))
            .Throws<SqliteException>();
        await db.OpenAsync(cancellationToken);
        sql.CommandText = "SELECT Payload FROM ReviewFlagActions";
        await Assert.That(await sql.ExecuteScalarAsync(cancellationToken)).IsEqualTo("action");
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
    [Arguments(false, "wrong")]
    [Arguments(false, "control")]
    [Arguments(false, "transient")]
    [Arguments(false, "stop")]
    public async Task PrivateChecksAndPromotion(bool dirty, string outcome, CancellationToken cancellationToken)
    {
        using var temp = new TemporaryDirectory();
        string database = Path.Combine(temp.Path, "epic.db");
        await TestDatabase.CreateAsync(database, cancellationToken);
        string folder = Directory.CreateDirectory(Path.Combine(temp.Path, "source")).FullName;
        await GitAsync(folder, cancellationToken, "init", "-b", "main");
        await GitAsync(folder, cancellationToken, "remote", "add", "origin", "https://example.test/team/source.git");
        await File.WriteAllTextAsync(Path.Combine(folder, "Rules.cs"), (outcome == "refuted" ? "bool Allow(bool dispatched) => !dispatched;\r\n" : "bool Allow(bool dispatched) => true;\r\n"), cancellationToken);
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
        var model = new Responses(dirty || outcome == "transient" ? folder : null, outcome);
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
        await Assert.That(model.Calls).IsEqualTo(2);
        await Assert.That(scan.Intent.Question).IsEqualTo(draft.Question!);
        await Assert.That(scan.Timing?.Running >= scan.QueuedAt && scan.Timing?.Ended >= scan.Timing?.Running).IsTrue();
        await Assert.That(scan.Tracks!.Length).IsEqualTo(!flagged ? 0 : outcome == "confirmed" ? 2 : 1);
        await Assert.That(api.Promotions).IsEqualTo(0);
        await Assert.That(api.Leaked).IsFalse();
        if (!flagged)
        {
            return;
        }

        LiveCommand Command(string action, FlagReview target) => new(action, scanId, FlagId: target.FlagId, Revision: target.Revision,
            RequestId: Guid.NewGuid(), Version: scan.Step.Sequence, Digest: target.ApprovalDigest);
        async Task<FlagReview> WaitAsync(int index)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            do
            {
                await Task.Delay(75, timeout.Token);
                scan = (await live.ExecuteAsync(local, new("read"), timeout.Token)).Scans!.Single();
            }
            while (scan.Tracks![index].Pending != null);
            return scan.Tracks[index];
        }

        int selected = scan.Tracks.Length - 1;
        LiveCommand verify = Command("verify", scan.Tracks[selected]);
        await Assert.That(async () => await live.ExecuteAsync(local, verify with { Revision = "stale" }, cancellationToken))
            .Throws<ReviewValidationException>();
        await live.ExecuteAsync(local, verify, cancellationToken);
        await live.ExecuteAsync(local, verify, cancellationToken);
        if (outcome == "stop")
        {
            await model.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            await live.ExecuteAsync(local, verify with { Action = "cancelCheck" }, cancellationToken);
        }

        FlagReview track = await WaitAsync(selected);
        await live.ExecuteAsync(local, verify, cancellationToken);
        if (selected > 0)
        {
            LiveCommand crossFlag = Command("verify", scan.Tracks![0]) with { RequestId = verify.RequestId };
            await Assert.That(async () => await live.ExecuteAsync(local, crossFlag, cancellationToken))
                .Throws<ReviewValidationException>();
        }

        await Assert.That(model.Calls).IsEqualTo(3);
        bool valid = !dirty && outcome is not ("self" or "stop" or "transient");
        VerificationRun? proof = track.History.Single().Proof;
        await Assert.That(proof != null).IsEqualTo(valid);
        await Assert.That(track.Finding != null).IsEqualTo(valid && outcome == "confirmed");
        using var db = new SqliteConnection($"Data Source={database}");
        await db.OpenAsync(cancellationToken);
        using SqliteCommand count = db.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM ReviewVerificationRuns";
        await Assert.That((long)(await count.ExecuteScalarAsync(cancellationToken))!).IsEqualTo(valid ? 1L : 0L);
        if (dirty)
        {
            await Assert.That(track.History.Single().Outcome).IsEqualTo("Refused");
            await Assert.That(async () => await live.ExecuteAsync(local, draft, cancellationToken)).Throws<ReviewValidationException>();
            return;
        }

        if (outcome != "confirmed")
        {
            if (valid)
            {
                await Assert.That(proof!.Result.Verdict).IsEqualTo(outcome == "refuted" ? "refuted" : "inconclusive");
            }

            await Assert.That(async () => await live.ExecuteAsync(local, Command("share", track), cancellationToken))
                .Throws<ReviewValidationException>();
            await Assert.That(api.Promotions).IsEqualTo(0);
            return;
        }

        await Assert.That(proof!.Result.Model).IsEqualTo("resolved-model");
        await Assert.That(proof.Head).IsEqualTo(scan.Manifest.Head);
        await Assert.That(proof.Branch).IsEqualTo("main");
        await Assert.That(proof.Measured!.ControlActual).IsEqualTo("true");
        await Assert.That(proof.IntentDigest).IsEqualTo(scan.Manifest.Digest);
        await Assert.That(track.Preview!.Level).IsEqualTo("Reproduced");
        await Assert.That(scan.Tracks![0].State).IsEqualTo("Pending");
        LiveCommand publish = Command("share", track);
        await Assert.That(async () => await live.ExecuteAsync(local, publish with { Digest = "changed" }, cancellationToken))
            .Throws<ReviewValidationException>();
        await live.ExecuteAsync(local, publish, cancellationToken);
        LiveResult repeated = await live.ExecuteAsync(local, publish, cancellationToken);
        scan = repeated.Scans!.Single();
        track = scan.Tracks![selected];
        await Assert.That(track.PublishedAt.HasValue).IsTrue();
        await Assert.That(api.Promotions).IsEqualTo(1);
        var excerpt = new LiveCommand("excerpt", scanId, Digest: track.Finding!.ProofHash, FindingId: track.Finding.FindingId);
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
        await Assert.That(await checkout.ExcerptAsync(local, track.Finding with { Location = "Rules.cs:999" }, cancellationToken)).IsNull();
        await Assert.That(await checkout.ExcerptAsync(local, track.Finding with { Location = "../Rules.cs:1" }, cancellationToken)).IsNull();
        SourceTree newer = await checkout.CaptureAsync(local, repository, ["Rules.cs"], cancellationToken);
        ReviewExcerpt? middle = await checkout.ExcerptAsync(local, track.Finding with { Head = newer.Head, Location = "Rules.cs:4" }, cancellationToken);
        await Assert.That(middle!.FirstLine).IsEqualTo(2);
        await Assert.That(middle.Line).IsEqualTo(4);
        await Assert.That(string.Join("|", middle.Lines)).IsEqualTo("second|third|changed after promotion|fifth|sixth");
        api.Reader = "another member";
        LiveResult page = await live.ExecuteAsync(local, new("shared"), cancellationToken);
        WorkspaceFindingSummary summary = page.Shared!.Single();
        await Assert.That(page.Next).IsEqualTo("1234-25");
        LiveResult next = await live.ExecuteAsync(local, new("shared", Cursor: page.Next), cancellationToken);
        await Assert.That(next.Next).IsNull();
        await Assert.That(next.Shared!).IsEmpty();
        await Assert.That(summary.FindingId).IsEqualTo(track.Finding.FindingId);
        LiveResult details = await live.ExecuteAsync(local, new("detail", scanId, FindingId: summary.FindingId), cancellationToken);
        await Assert.That(details.Detail!.Finding).IsEqualTo(track.Finding);
        await Assert.That(details.Detail.Before).IsEqualTo(2);
        LiveResult older = await live.ExecuteAsync(local, new("detail", scanId, FindingId: summary.FindingId,
            Before: details.Detail.Before), cancellationToken);
        await Assert.That(older.Detail!.Before).IsNull();
        LiveResult sharedResult = await live.ExecuteAsync(local, excerpt, cancellationToken);
        await Assert.That(sharedResult.Excerpt!.Lines.Single()).IsEqualTo("bool Allow(bool dispatched) => true;");
        await Assert.That(sharedResult.Scans).IsNull();
        await Assert.That(sharedResult.Account.Owner).IsEqualTo(api.Reader);
        api.Reader = "owner";
        await live.ExecuteAsync(local, Command("decide", track) with { Decision = "FixProposed" }, cancellationToken);
        track = await WaitAsync(selected);
        await Assert.That(async () => await live.ExecuteAsync(local, Command("decide", track) with { Decision = "Resolved" }, cancellationToken))
            .Throws<ReviewValidationException>();
        await File.WriteAllTextAsync(Path.Combine(folder, "Rules.cs"), "bool Allow(bool dispatched) => !dispatched;\r\n", cancellationToken);
        await GitAsync(folder, cancellationToken, "-c", "user.name=Review", "-c", "user.email=review@example.test", "commit", "-am", "Fix");
        MakeGitObjectsWritable(folder);
        ReviewTarget fix = (await live.ExecuteAsync(local, new("target", scanId), cancellationToken)).Target!;
        LiveCommand resolve = Command("resolve", track) with { Head = fix.Head, Branch = fix.Branch };
        await live.ExecuteAsync(local, resolve with { Branch = "other", RequestId = Guid.NewGuid() }, cancellationToken);
        track = await WaitAsync(selected);
        await Assert.That(track.History.Last().Outcome).IsEqualTo("Refused");
        resolve = resolve with { Version = scan.Step.Sequence };
        await live.ExecuteAsync(local, resolve, cancellationToken);
        track = await WaitAsync(selected);
        await Assert.That(track.State).IsEqualTo("Resolved");
        await Assert.That(track.History.Last().Proof!.Measured!.Actual).IsEqualTo("false");
        await Assert.That(track.History.Last().Proof!.Measured!.ControlActual).IsEqualTo("true");
        await Assert.That(track.Preview!.Version).IsEqualTo(2);
        await Assert.That(track.Preview.Head).IsEqualTo(fix.Head);
        await Assert.That(track.Finding!.Head).IsEqualTo(scan.Manifest.Head);
        await live.ExecuteAsync(local, resolve, cancellationToken);
        await Assert.That(model.Calls).IsEqualTo(4);
        await File.WriteAllTextAsync(Path.Combine(folder, "Rules.cs"), "bool Allow(bool dispatched) => true; // changed\r\n", cancellationToken);
        await GitAsync(folder, cancellationToken, "-c", "user.name=Review", "-c", "user.email=review@example.test", "commit", "-am", "Unsupported");
        MakeGitObjectsWritable(folder);
        ReviewTarget unknown = (await live.ExecuteAsync(local, new("target", scanId), cancellationToken)).Target!;
        await live.ExecuteAsync(local, Command("resolve", track) with { Head = unknown.Head, Branch = unknown.Branch }, cancellationToken);
        track = await WaitAsync(selected);
        await Assert.That(track.History.Last().Outcome).IsEqualTo("inconclusive");
        await File.WriteAllTextAsync(Path.Combine(folder, "Rules.cs"), "bool Allow(bool dispatched) => true;\r\n", cancellationToken);
        await GitAsync(folder, cancellationToken, "-c", "user.name=Review", "-c", "user.email=review@example.test", "commit", "-am", "Regression");
        MakeGitObjectsWritable(folder);
        ReviewTarget regression = (await live.ExecuteAsync(local, new("target", scanId), cancellationToken)).Target!;
        await live.ExecuteAsync(local, Command("resolve", track) with { Head = regression.Head, Branch = regression.Branch }, cancellationToken);
        track = await WaitAsync(selected);
        await Assert.That(track.State).IsEqualTo("Reopened");
        await Assert.That((long)(await count.ExecuteScalarAsync(cancellationToken))!).IsEqualTo(4L);
        await GitAsync(folder, cancellationToken, "remote", "set-url", "origin", "https://example.test/other/repo.git");
        await Assert.That((await live.ExecuteAsync(local, excerpt, cancellationToken)).Excerpt).IsNull();
        await Assert.That(api.Promotions).IsEqualTo(1);
        await Assert.That(model.Calls).IsEqualTo(6);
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
        var legacy = new VerificationRun(scan.FlagId(0), "main", manifest.Head, "tree", "input",
            first with { ResponseId = "third", Started = at.AddSeconds(12), Finished = at.AddSeconds(22), Verdict = "confirmed", Control = "Pending orders can still be cancelled." });
        scan = scan with { Verification = legacy };
        var finding = new SharedReview(account.WorkspaceId, account.Owner, scanId, new Guid("40000000-0000-0000-0000-000000000004"),
            manifest.Repository, manifest.Branch, manifest.Head, manifest.Digest, first.Title, first.Impact, "Rules.cs:1",
            first.Model, legacy.Result.Model, legacy.Result.Finished, ReviewScan.Hash(new { claim = first, run = legacy }));
        journal.Append(scope, scan with { Finding = finding, Step = new(5, "Completed", 2, ReviewScan.Hash(finding)) });
        await Capture("reviews_live_apply", "stop", "completed");
        // A second completed investigation carries two independently addressable observations.
        var next = new Guid("60000000-0000-0000-0000-000000000006");
        BehaviorClaim claim = new("Allow(true)", "false", "true", "Allow(false)", "true", "Dispatched orders are rejected");
        ReviewScan pair = new ReviewScan(local, repository, account, manifest with { ScanId = next }, intent, at.AddMinutes(1),
            new(4, "Completed", 2), [first with { Claim = claim }, second with
            {
                Verdict = "flag", Title = "Batch ignores dispatch", Claim = claim, File = first.File, Line = first.Line
            }]).FinishInvestigation();
        journal.Append(scope, pair with { Step = new(3, "Investigating", 1) }, 0);
        journal.Append(scope, pair, 1);
        await Capture("reviews_live_read", "read", "selective");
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
        private WorkspaceFindingDetail? _published;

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
            if (path.EndsWith("/updates", StringComparison.Ordinal))
            {
                SignedUpdate approval = JsonSerializer.Deserialize<SignedUpdate>(body, JsonSerializerOptions.Web)!;
                _published = new(approval.Update.Finding, DateTimeOffset.UtcNow, [], null);
                Leaked |= body.Contains("bool Allow", StringComparison.Ordinal) || body.Contains("True for dispatched", StringComparison.Ordinal);
                Promotions++;
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new FindingReceipt(approval.Update, DateTimeOffset.UtcNow, "Reviewer")) };
            }

            if (request.Method == HttpMethod.Get && _published is { } detail && path.EndsWith(
                $"/scans/{detail.Finding.ScanId:D}/findings/{detail.Finding.FindingId:D}", StringComparison.Ordinal))
            {
                return new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(detail with { Before = request.RequestUri.Query == "?before=2" ? null : 2 })
                };
            }

            if (path.EndsWith("/findings", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Get)
                {
                    if (request.RequestUri.Query == "?cursor=1234-25")
                    {
                        return new(HttpStatusCode.OK) { Content = JsonContent.Create(new WorkspaceFindingPage([], null)) };
                    }

                    WorkspaceFindingSummary[] items = _published is { Finding: { } f } ?
                        [new(f.ScanId, f.FindingId, f.Title, f.Location, "Open", _published.PublishedAt, _published.PublishedAt, "Reviewer")] : [];
                    return new(HttpStatusCode.OK) { Content = JsonContent.Create(new WorkspaceFindingPage(items, "1234-25")) };
                }

                Approval approval = JsonSerializer.Deserialize<Approval>(body, JsonSerializerOptions.Web)!;
                _published = new(approval.Finding, DateTimeOffset.UtcNow, [], null);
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

        /// <summary>Make the stop race deterministic.</summary>
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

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
                string path = Path.Combine(dirty, "untracked.txt");
                await File.WriteAllTextAsync(path, "changed\r\n", cancellationToken);
                if (outcome == "transient")
                {
                    File.Delete(path);
                    await Task.Delay(200, cancellationToken);
                }
            }

            if (number == 3 && outcome == "stop")
            {
                Entered.SetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            string verdict = number switch
            {
                1 when outcome != "none" => "flag", 2 when outcome == "confirmed" => "flag", 1 or 2 => "none",
                _ => outcome == "inconclusive" ? "inconclusive" : "observed"
            };
            int identity = number == 3 && outcome == "self" ? 1 : number;
            string text = JsonSerializer.Serialize(new { verdict, title = "Dispatch is ignored", impact = "Cancelled after dispatch",
                file = "Rules.cs", line = 1, evidence = "True for dispatched", control = "True for pending",
                trigger = outcome == "wrong" && number == 3 ? "Another behavior" : "Allow(true)", expected = "false",
                observed = "true", controlCase = "Allow(false)", controlExpected = "true", falsifier = "Dispatch is rejected",
                actual = outcome == "refuted" || number == 4 ? "false" : "true", controlActual = outcome == "control" ? "false" : "true" });
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { status = "completed", id = "response-" + identity, model = "resolved-model",
                    output = new[] { new { type = "message", content = new[] { new { type = "output_text", text } } } } })
            };
        }
    }
}
