using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Epic.Backlog;
using Epic.Backlog.Domain;
using Epic.ContractTests.LocalCopy;
using Epic.Database.Migrations;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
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
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Protocol;
using Observation = Epic.Reviews.Live.Observation;

namespace Epic.ContractTests;

/// <summary>Exercise real Git, the provider adapter, sign-in transport and the migrated SQLite database together.</summary>
[Property("Boundary", "Contract")]
[Timeout(90_000)]
public sealed class LiveReviewTests
{
    // How long a test waits for a step that needs no real time.
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(10);

    // A connection that fails after the request left, so that its answer is lost.
    private static readonly Reply s_lost = new(default, Unanswered: HostUnavailableReason.NoAnswer);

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
        ReviewHost host = Connected(transport, TimeProvider.System);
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

    /// <summary>The catalog of a host is a single account or an array, and an array of one names the workspace.</summary>
    /// <param name="many">Whether the host answers an array.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Catalog_NamesOneAccount_IsUsedInBothForms(bool many, CancellationToken cancellationToken)
    {
        // Arrange
        var account = new ReviewAccount(Guid.NewGuid(), "owner");
        using var transport = new HostTransport(new ScriptedAnswers([new(HttpStatusCode.OK, many ? new[] { account } : account)]), TimeSpan.FromSeconds(15));

        // Act
        ReviewAccount read = await Connected(transport, TimeProvider.System).AccountAsync(cancellationToken);

        // Assert
        await Assert.That(read).IsEqualTo(account);
    }

    /// <summary>
    /// A catalog that names no single account gives the person a message through the tool, and the PC sends nothing after it.
    /// </summary>
    /// <param name="catalog">The JSON that the host answers.</param>
    /// <param name="message">A part of what the person reads.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    [Arguments("[]", "offers you no workspace for Reviews")]
    [Arguments("""[{"workspaceId":"50000000-0000-0000-0000-000000000005","owner":"a"},{"workspaceId":"60000000-0000-0000-0000-000000000006","owner":"a"}]""",
        "offers Reviews in several workspaces")]
    [Arguments("{}", "cannot read")]
    [Arguments("null", "cannot read")]
    [Arguments("[null]", "cannot read")]
    [Arguments("\"text\"", "cannot read")]
    [Arguments("""{"workspaceId":"not an ID","owner":"a"}""", "cannot read")]
    [Arguments("""{"workspaceId":5,"owner":"a"}""", "cannot read")]
    [Arguments("""{"workspaceId":"00000000-0000-0000-0000-000000000000","owner":"a"}""", "cannot read")]
    [Arguments("""{"workspaceId":"50000000-0000-0000-0000-000000000005"}""", "cannot read")]
    [Arguments("{", "cannot read")]
    public async Task Catalog_NamesNoSingleAccount_IsRefusedWithAMessage(string catalog, string message, CancellationToken cancellationToken)
    {
        // Arrange
        using var temp = new TemporaryDirectory();
        string database = Path.Combine(temp.Path, "epic.db");
        await TestDatabase.CreateAsync(database, cancellationToken);
        await using ServiceProvider services = new ServiceCollection().AddReviewsPersistence(database).BuildServiceProvider();
        var api = new CatalogOnly(catalog);
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        using var device = new ReviewDevice(ECDsa.Create(ECCurve.NamedCurves.nistP256));
        using var agent = new ReviewAgent(new HttpClient(new Responses(null)), "test", "review-model");
        var local = Guid.NewGuid();
        var live = new LiveReviews(Connected(transport, TimeProvider.System), device, new ReviewSources(services),
            new ReviewCheckout(new Assignment(new(local, "Workspace", Guid.NewGuid(), "Source", null, temp.Path))),
            services.GetRequiredService<ScanJournal>(), agent);
        var module = new ReviewsModule(database, ConnectedIndex.Settings);
        module.AttachToApp(WorkspaceModule.AppUri);

        // Act
        CallToolResult answer = await RegisteredTools.InvokeAsync(module, collection =>
        {
            collection.AddSingleton(live);
            collection.AddSingleton<ICapabilityAuthorization>(new Allowed());
        }, "reviews_live_read", new { workspaceId = local, request = new { action = "shared" } }, cancellationToken);

        // Assert
        await Assert.That(answer.IsError).IsTrue();
        await Assert.That(string.Concat(answer.Content.OfType<TextContentBlock>().Select(static block => block.Text))).Contains(message);
        await Assert.That(api.Requests).IsEqualTo(1);
    }

    /// <summary>
    /// A host of one account answers its catalog with the one account that Reviews serves, so the PC reviews in that workspace and
    /// not in the local one. Without an enrollment of the person, device and repository it refuses the queue: the PC sends it
    /// once, asks for no enrollment, runs no model and keeps no scan.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task SingleAccountHost_QueueWithoutEnrollment_IsRefusedAndKeepsNoScan(CancellationToken cancellationToken)
    {
        // Arrange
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
        var local = Guid.NewGuid();
        var repository = Guid.NewGuid();
        var api = new SingleAccountHostWithoutEnrollment(Guid.NewGuid());
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        using var device = new ReviewDevice(ECDsa.Create(ECCurve.NamedCurves.nistP256));
        var model = new Responses(null);
        using var agent = new ReviewAgent(new HttpClient(model), "test", "review-model");
        var checkout = new ReviewCheckout(new Assignment(new(local, "Workspace", repository, "Source", null, folder)));
        var live = new LiveReviews(Connected(transport, TimeProvider.System), device, new ReviewSources(services), checkout,
            services.GetRequiredService<ScanJournal>(), agent);
        var draft = new LiveCommand("preview", Guid.NewGuid(), RepositoryId: repository, Question: "Can a dispatched order be cancelled?",
            Checks: ["Main path"], Files: ["Rules.cs"]);

        // Act
        LiveResult preview = await live.ExecuteAsync(local, draft, cancellationToken);
        ReviewValidationException? refusal = await Assert.That(async () => await live.ExecuteAsync(local,
            draft with { Action = "queue", Digest = preview.Preview!.Manifest.Digest }, cancellationToken)).Throws<ReviewValidationException>();
        LiveResult after = await live.ExecuteAsync(local, new("read"), cancellationToken);

        // Assert
        await Assert.That(preview.Account).IsEqualTo(new ReviewAccount(api.Workspace, SingleAccountHostWithoutEnrollment.Owner));
        await Assert.That(refusal!.Message).Contains("the device and repository enrollment shown in the preview");
        await Assert.That(api.Requests.Where(static request => request.StartsWith("POST", StringComparison.Ordinal)))
            .IsEquivalentTo([$"POST /api/reviews/v1/workspaces/{api.Workspace:D}/scans"]);
        await Assert.That(after.Scans!).IsEmpty();
        await Assert.That(model.Calls).IsEqualTo(0);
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
        ReviewHost host = Connected(transport, TimeProvider.System);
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

    /// <summary>A refused publication tells the reviewer what the host refused. A refusal without a known reason keeps the general advice.</summary>
    /// <param name="reason">The <c>reason</c> of the 409 answer, or no body.</param>
    /// <param name="advice">A part of what the person reads, in words that hold for every refusal of that reason.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    [Arguments("InvalidProjection", "could not match this approval to the scan")]
    [Arguments("InvalidTransition", "does not accept this state at this point, or the update does not repeat the facts of the check it builds on.")]
    [Arguments("InsufficientEvidence", "does not accept the evidence for this change: it is incomplete, does not fit the new state")]
    [Arguments("VersionConflict",
        "holds another version of this finding or of this flag, expects another version number, or does not have this scan for your account.")]
    [Arguments("VersionLimit", "the most versions the host keeps")]
    [Arguments("Unknown", "The scan or its approval changed. Refresh Live review.")]
    [Arguments(null, "The scan or its approval changed. Refresh Live review.")]
    public async Task HostRefusal_NamesItsReason(string? reason, string advice, CancellationToken cancellationToken)
    {
        // Arrange
        var account = new ReviewAccount(Guid.NewGuid(), "owner");
        var original = new SharedReview(account.WorkspaceId, account.Owner, Guid.NewGuid(), Guid.NewGuid(), new string('A', 64), "main",
            new string('a', 40), new string('D', 64), "Dispatch is ignored", "Cancellation after dispatch", "Rules.cs:1", "model", "model",
            DateTimeOffset.UtcNow, new string('E', 64));
        var signed = new SignedUpdate(new FindingUpdate(original, Guid.NewGuid(), new string('B', 64), 2, "Resolved", new string('b', 40),
            "main", "model", "Reproduced", DateTimeOffset.UtcNow, new string('C', 64), "refuted"), "signature");
        var api = new ScriptedAnswers([new(HttpStatusCode.Conflict, reason == null ? null : new { reason })]);
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        var clock = new HeldClock();

        // Act
        ReviewValidationException? refusal = await Assert.That(() => Connected(transport, clock).ShareAsync(account, signed, cancellationToken)
            .WaitAsync(s_bound, cancellationToken)).Throws<ReviewValidationException>();

        // Assert
        await Assert.That(refusal!.Message).Contains(advice);
        await Assert.That(api.Sent.Count).IsEqualTo(1);
        await Assert.That(clock.Waiting.IsCompleted).IsFalse();
    }

    /// <summary>A refused queue or progress step is sent once, without a wait, and keeps the general advice.</summary>
    /// <param name="suffix">The route below the scans of the workspace: none for a queue, <c>progress</c> for a step.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    [Arguments("")]
    [Arguments("progress")]
    public async Task Refusal_OfAQueueOrAStep_IsNotSentAgain(string suffix, CancellationToken cancellationToken)
    {
        // Arrange
        var account = new ReviewAccount(Guid.NewGuid(), "owner");
        var scan = Guid.NewGuid();
        object body = suffix.Length == 0
            ? new ScanManifest(scan, null, new string('A', 64), "main", new string('a', 40), new string('D', 64), "model", 2, "key")
            : new ScanStep(1, "Running", 0);
        var api = new ScriptedAnswers([new(HttpStatusCode.Conflict)]);
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        var clock = new HeldClock();

        // Act
        ReviewValidationException? refusal = await Assert.That(() => Connected(transport, clock).WriteAsync(account, scan, suffix, body,
            cancellationToken).WaitAsync(s_bound, cancellationToken)).Throws<ReviewValidationException>();

        // Assert
        await Assert.That(refusal!.Message).IsEqualTo("The scan or its approval changed. Refresh Live review.");
        await Assert.That(api.Sent.Count).IsEqualTo(1);
        await Assert.That(clock.Waiting.IsCompleted).IsFalse();
    }

    /// <summary>
    /// A write that the host answers with any failure other than 502, 503 or 504 is sent once and without a wait, even
    /// though the host would answer a repeat with a receipt.
    /// </summary>
    /// <param name="status">The status of the first answer.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    [Arguments(HttpStatusCode.InternalServerError)]
    [Arguments(HttpStatusCode.BadRequest)]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.TooManyRequests)]
    public async Task OtherFailingAnswer_IsSentOnceWithoutAWait(HttpStatusCode status, CancellationToken cancellationToken)
    {
        // Arrange
        var account = new ReviewAccount(Guid.NewGuid(), "owner");
        var scan = Guid.NewGuid();
        var step = new ScanStep(1, "Running", 0);
        var api = new ScriptedAnswers([new(status), new(HttpStatusCode.OK, new ReviewReceipt(scan, account.Owner, DateTimeOffset.UtcNow, step))]);
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        var clock = new HeldClock();

        // Act
        await Assert.That(() => PastTheWaitAsync(Connected(transport, clock).WriteAsync(account, scan, "progress", step, cancellationToken), clock)
            .WaitAsync(s_bound, cancellationToken)).Throws<ReviewValidationException>();

        // Assert
        await Assert.That(api.Sent.Count).IsEqualTo(1);
        await Assert.That(clock.Waiting.IsCompleted).IsFalse();
    }

    /// <summary>
    /// A write whose answer is a redirect, or is larger than the PC reads, is sent once and without a wait, even though
    /// the host would answer a repeat with a receipt.
    /// </summary>
    /// <param name="status">The status of the first answer.</param>
    /// <param name="length">The length of the text in the body of the first answer, or 0 for no body.</param>
    /// <param name="reason">The reason the transport gives for the first answer.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    [Arguments(HttpStatusCode.Found, 0, HostUnavailableReason.Redirected)]
    // The body holds a little more than the 2,000,000 bytes that ReviewHost reads at most.
    [Arguments(HttpStatusCode.OK, 2_000_000, HostUnavailableReason.AnswerTooLarge)]
    public async Task UnusableAnswer_IsSentOnceWithoutAWait(HttpStatusCode status, int length, HostUnavailableReason reason,
        CancellationToken cancellationToken)
    {
        // Arrange
        var account = new ReviewAccount(Guid.NewGuid(), "owner");
        var scan = Guid.NewGuid();
        var step = new ScanStep(1, "Running", 0);
        object? body = length == 0 ? null : new { code = new string('x', length) };
        var api = new ScriptedAnswers([new(status, body),
            new(HttpStatusCode.OK, new ReviewReceipt(scan, account.Owner, DateTimeOffset.UtcNow, step))]);
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        var clock = new HeldClock();

        // Act
        HostUnavailableException? failure = await Assert.That(() => PastTheWaitAsync(Connected(transport, clock).WriteAsync(account, scan,
            "progress", step, cancellationToken), clock).WaitAsync(s_bound, cancellationToken)).Throws<HostUnavailableException>();

        // Assert
        await Assert.That(failure!.Reason).IsEqualTo(reason);
        await Assert.That(api.Sent.Count).IsEqualTo(1);
        await Assert.That(clock.Waiting.IsCompleted).IsFalse();
    }

    /// <summary>
    /// A write that a changed sign-in, or a sign-in that cannot be renewed or read now, keeps from leaving is not tried
    /// again, even though the sign-in would give a token for the repeat.
    /// </summary>
    /// <param name="reason">Why the sign-in gives the write no token.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    [Arguments(HostUnavailableReason.SignInChanged)]
    [Arguments(HostUnavailableReason.SignInUnavailable)]
    [Arguments(HostUnavailableReason.KeptSignInUnavailable)]
    public async Task SignInThatKeepsAWriteBack_IsNotTriedAgain(HostUnavailableReason reason, CancellationToken cancellationToken)
    {
        // Arrange
        var account = new ReviewAccount(Guid.NewGuid(), "owner");
        var scan = Guid.NewGuid();
        var step = new ScanStep(1, "Running", 0);
        var api = new ScriptedAnswers([new(HttpStatusCode.OK, new ReviewReceipt(scan, account.Owner, DateTimeOffset.UtcNow, step))]);
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        var clock = new HeldClock();
        var tokens = new SignInThatFailsOnce(reason);

        // Act
        HostUnavailableException? failure = await Assert.That(() => PastTheWaitAsync(Connected(transport, clock, tokens).WriteAsync(account,
            scan, "progress", step, cancellationToken), clock).WaitAsync(s_bound, cancellationToken)).Throws<HostUnavailableException>();

        // Assert
        await Assert.That(failure!.Reason).IsEqualTo(reason);
        await Assert.That((tokens.Asked, api.Sent.Count)).IsEqualTo((1, 0));
        await Assert.That(clock.Waiting.IsCompleted).IsFalse();
    }

    /// <summary>
    /// A write whose answer is lost inside the sign-in scope of an operation, as Live review sends every write, is not
    /// sent once more as a sign-in that replaced the one it was sent as, and is not tried a third time.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task LostAnswer_IsNotSentOnceMoreAsAnotherSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        var account = new ReviewAccount(Guid.NewGuid(), "owner");
        var scan = Guid.NewGuid();
        var step = new ScanStep(1, "Running", 0);
        var api = new ScriptedAnswers([s_lost, new(HttpStatusCode.OK, new ReviewReceipt(scan, account.Owner, DateTimeOffset.UtcNow, step))]);
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        var clock = new HeldClock();
        int asked = 0;
        var person = new PersonOnThisPc { SignIn = () => ++asked == 1 ? "first" : "second" };
        using var operation = SignInScope.Begin();

        // Act
        HostUnavailableException? failure = await Assert.That(() => Connected(transport, clock, person).WriteAsync(account, scan, "progress",
            step, cancellationToken).WaitAsync(s_bound, cancellationToken)).Throws<HostUnavailableException>();

        // Assert
        await Assert.That(failure!.Reason).IsEqualTo(HostUnavailableReason.SignInChanged);
        await Assert.That((asked, api.Sent.Count)).IsEqualTo((2, 1));
        await Assert.That(clock.Waiting.IsCompleted).IsFalse();
    }

    /// <summary>
    /// A write that meets a passing failure of the host is sent once more with the same bytes, not before the
    /// Retry-After of the answer has passed, 1 second without one and 5 at most, and the host's receipt of the repeat
    /// counts.
    /// </summary>
    /// <param name="status">The status of the first answer.</param>
    /// <param name="retryAfter">The Retry-After of the first answer in seconds, or none.</param>
    /// <param name="seconds">The wait before the repeat.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    [Arguments(HttpStatusCode.GatewayTimeout, null, 1)]
    [Arguments(HttpStatusCode.ServiceUnavailable, 3, 3)]
    [Arguments(HttpStatusCode.BadGateway, 30, 5)]
    public async Task PassingFailure_SendsTheSameWriteOnceMoreAfterRetryAfter(HttpStatusCode status, int? retryAfter, int seconds,
        CancellationToken cancellationToken)
    {
        // Arrange
        var account = new ReviewAccount(Guid.NewGuid(), "owner");
        var scan = Guid.NewGuid();
        var step = new ScanStep(1, "Running", 0);
        object? notCommitted = status == HttpStatusCode.ServiceUnavailable ? new { code = "reviews.writeNotCommitted" } : null;
        var api = new ScriptedAnswers([new(status, notCommitted, retryAfter),
            new(HttpStatusCode.OK, new ReviewReceipt(scan, account.Owner, DateTimeOffset.UtcNow, step))]);
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        var clock = new HeldClock();
        Task<ReviewReceipt> write = Connected(transport, clock).WriteAsync(account, scan, "progress", step, cancellationToken);

        // Act
        TimeSpan wait = await clock.Waiting.WaitAsync(s_bound, cancellationToken);
        int sentWhileWaiting = api.Sent.Count;
        clock.Advance(wait - TimeSpan.FromTicks(1));
        int sentJustBeforeTheEnd = api.Sent.Count;
        clock.Advance(TimeSpan.FromTicks(1));
        ReviewReceipt receipt = await write.WaitAsync(s_bound, cancellationToken);

        // Assert
        await Assert.That(wait).IsEqualTo(TimeSpan.FromSeconds(seconds));
        await Assert.That((sentWhileWaiting, sentJustBeforeTheEnd)).IsEqualTo((1, 1));
        await Assert.That(receipt.Step).IsEqualTo(step);
        await Assert.That(api.Sent.Count).IsEqualTo(2);
        await Assert.That(api.Sent[1]).IsEqualTo(api.Sent[0]);
    }

    /// <summary>
    /// A write whose answer is lost is sent once more at once with the same bytes, and the host's receipt of the repeat
    /// counts: when no connection was made, when the connection failed after the request left, and when the answer did
    /// not come in the time a request gets.
    /// </summary>
    /// <param name="reason">How the first request ends without an answer.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    [Arguments(HostUnavailableReason.NoConnection)]
    [Arguments(HostUnavailableReason.NoAnswer)]
    [Arguments(HostUnavailableReason.TimedOut)]
    public async Task LostAnswer_SendsTheSameWriteOnceMoreAtOnce(HostUnavailableReason reason, CancellationToken cancellationToken)
    {
        // Arrange
        var account = new ReviewAccount(Guid.NewGuid(), "owner");
        var scan = Guid.NewGuid();
        var step = new ScanStep(1, "Running", 0);
        var api = new ScriptedAnswers([new(default, Unanswered: reason),
            new(HttpStatusCode.OK, new ReviewReceipt(scan, account.Owner, DateTimeOffset.UtcNow, step))]);
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        var clock = new HeldClock();

        // Act
        ReviewReceipt receipt = await Connected(transport, clock).WriteAsync(account, scan, "progress", step, cancellationToken)
            .WaitAsync(s_bound, cancellationToken);

        // Assert
        await Assert.That(receipt.Step).IsEqualTo(step);
        await Assert.That(api.Sent.Count).IsEqualTo(2);
        await Assert.That(api.Sent[1]).IsEqualTo(api.Sent[0]);
        await Assert.That(clock.Waiting.IsCompleted).IsFalse();
    }

    /// <summary>A write whose answer is lost and whose repeat meets a 503 is not sent a third time, and names no cause.</summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task LostAnswer_ThenUnavailable_StopsAtTwoSends(CancellationToken cancellationToken)
    {
        // Arrange
        var account = new ReviewAccount(Guid.NewGuid(), "owner");
        var api = new ScriptedAnswers([s_lost, new(HttpStatusCode.ServiceUnavailable)]);
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        var clock = new HeldClock();

        // Act
        ReviewValidationException? failure = await Assert.That(() => Connected(transport, clock).WriteAsync(account, Guid.NewGuid(), "progress",
            new ScanStep(1, "Running", 0), cancellationToken).WaitAsync(s_bound, cancellationToken)).Throws<ReviewValidationException>();

        // Assert
        await Assert.That(failure!.Message).IsEqualTo("The connected host is unavailable now (503). Try again in a moment.");
        await Assert.That(api.Sent.Count).IsEqualTo(2);
        await Assert.That(clock.Waiting.IsCompleted).IsFalse();
    }

    /// <summary>
    /// A write that fails again after its repeat is not sent a third time. Only a 503 that says the write did not commit
    /// names the storage of the host.
    /// </summary>
    /// <param name="code">The <c>code</c> of both 503 answers, or no body.</param>
    /// <param name="message">What the person reads.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    [Arguments("reviews.writeNotCommitted", "The host cannot use its storage now. Retry the same action in a moment.")]
    [Arguments("backlog.writeNotCommitted", "The connected host is unavailable now (503). Try again in a moment.")]
    [Arguments(null, "The connected host is unavailable now (503). Try again in a moment.")]
    public async Task LastingUnavailability_NamesTheStorageOnlyForAWriteNotCommitted(string? code, string message,
        CancellationToken cancellationToken)
    {
        // Arrange
        var account = new ReviewAccount(Guid.NewGuid(), "owner");
        object? body = code == null ? null : new { code };
        var api = new ScriptedAnswers([new(HttpStatusCode.ServiceUnavailable, body), new(HttpStatusCode.ServiceUnavailable, body)]);
        using var transport = new HostTransport(api, TimeSpan.FromSeconds(15));
        var clock = new HeldClock();

        // Act
        ReviewValidationException? failure = await Assert.That(() => PastTheWaitAsync(Connected(transport, clock).WriteAsync(account,
            Guid.NewGuid(), "progress", new ScanStep(1, "Running", 0), cancellationToken), clock).WaitAsync(s_bound, cancellationToken))
            .Throws<ReviewValidationException>();

        // Assert
        await Assert.That(failure!.Message).IsEqualTo(message);
        await Assert.That(api.Sent.Count).IsEqualTo(2);
    }

    private static ReviewHost Connected(HostTransport transport, TimeProvider clock, IHostAccessTokens? tokens = null) =>
        new(new HostConnection(ConnectedIndex.Settings, transport, tokens ?? new PersonOnThisPc()), ConnectedIndex.Settings, clock);

    // Lets the one wait before a repeat pass as soon as it starts, and gives what the write gives.
    private static async Task<T> PastTheWaitAsync<T>(Task<T> write, HeldClock clock)
    {
        if (await Task.WhenAny(write, clock.Waiting) != write)
        {
            clock.Advance(await clock.Waiting);
        }

        return await write;
    }

    /// <summary>One answer of <see cref="ScriptedAnswers"/>.</summary>
    /// <param name="Status">The status of the answer.</param>
    /// <param name="Body">The JSON body of the answer, or none.</param>
    /// <param name="RetryAfter">The <c>Retry-After</c> of the answer in seconds, or none.</param>
    /// <param name="Unanswered">
    /// How the request ends without an answer, as the reason that the transport gives for it, or <see langword="null"/>
    /// when it is answered.
    /// </param>
    private sealed record Reply(HttpStatusCode Status, object? Body = null, int? RetryAfter = null, HostUnavailableReason? Unanswered = null);

    /// <summary>Answers each request with the next scripted answer and keeps the body of every request.</summary>
    private sealed class ScriptedAnswers(Reply[] script) : HttpMessageHandler
    {
        private readonly List<string> _sent = [];

        /// <summary>The request bodies in the order they arrived.</summary>
        internal IReadOnlyList<string> Sent => _sent;

        /// <inheritdoc />
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _sent.Add(request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            Reply reply = script[_sent.Count - 1];
            if (reply.Unanswered is { } reason)
            {
                throw Unanswered(reason);
            }

            var answer = new HttpResponseMessage(reply.Status);
            if (reply.Body != null)
            {
                answer.Content = JsonContent.Create(reply.Body);
            }

            if (reply.RetryAfter is { } seconds)
            {
                answer.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
            }

            return answer;
        }

        // What the handler throws when a request gets no answer, in the form that the transport reads the reason from.
        private static Exception Unanswered(HostUnavailableReason reason) => reason switch
        {
            // No connection is made, so the request never leaves.
            HostUnavailableReason.NoConnection => new HttpRequestException(HttpRequestError.ConnectionError, "No connection could be made."),
            // The connection closes after the request left, so its answer is lost.
            HostUnavailableReason.NoAnswer => new HttpRequestException("The connection closed before the answer arrived."),
            // The request ends without the caller asking, as it does when the time that a request gets has run out. No
            // real time passes.
            HostUnavailableReason.TimedOut => new TaskCanceledException("The time that the request gets has run out."),
            _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "A request ends without an answer only in these ways.")
        };
    }

    /// <summary>
    /// Keeps time still until a test moves it on, and tells when the first wait starts, so a test follows a wait
    /// without sleeping.
    /// </summary>
    private sealed class HeldClock : TimeProvider
    {
        private readonly FakeTimeProvider _time = new();
        private readonly TaskCompletionSource<TimeSpan> _waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The length of the first wait, once it has started.</summary>
        internal Task<TimeSpan> Waiting => _waiting.Task;

        /// <summary>Moves the time on and ends every wait that is due by then.</summary>
        /// <param name="by">How far the time moves.</param>
        internal void Advance(TimeSpan by) => _time.Advance(by);

        /// <inheritdoc />
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = _time.CreateTimer(callback, state, dueTime, period);
            _waiting.TrySetResult(dueTime);
            return timer;
        }
    }

    /// <summary>
    /// A sign-in that gives no token the first time a request asks for one, for the reason that a test names, and gives
    /// the token of one sign-in every time after that. It counts how often a request asked.
    /// </summary>
    /// <param name="reason">Why the first request gets no token.</param>
    private sealed class SignInThatFailsOnce(HostUnavailableReason reason) : IHostAccessTokens
    {
        /// <summary>How often a request asked for a token.</summary>
        internal int Asked { get; private set; }

        /// <inheritdoc />
        public ValueTask<HostAccess?> CurrentAsync(CancellationToken cancellationToken) => ++Asked == 1
            ? throw new HostUnavailableException(reason)
            : ValueTask.FromResult<HostAccess?>(new HostAccess(ConnectedIndex.Token, "first"));

        /// <inheritdoc />
        public ValueTask<HostAccess?> RenewAsync(HostAccess refused, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The host refuses no token of this sign-in.");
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

            Plan plan = Plan.Empty with
            {
                Milestones = [new("m", "Ship", Outcome: "Complete dispatch")],
                Gates = [new("g", "m", "Orders", "Guard cancellation")],
                Tests = [new("t", "g", "Race", "Dispatch wins")]
            };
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

    /// <summary>Answers every request with one JSON text, as a host answers its catalog.</summary>
    /// <param name="catalog">The body of the answer, which need not be valid JSON.</param>
    private sealed class CatalogOnly(string catalog) : HttpMessageHandler
    {
        /// <summary>How many requests arrived.</summary>
        internal int Requests { get; private set; }

        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(catalog, System.Text.Encoding.UTF8, "application/json")
            });
        }
    }

    /// <summary>
    /// Answers as a host of one account does for a person whose PC is not enrolled: one account in the catalog, an empty 403 for a
    /// queue, and no route for a request or a list of enrollments, which gives an empty 413 for a body and 404 for a read.
    /// </summary>
    /// <param name="workspace">The one workspace in which the host serves Reviews.</param>
    private sealed class SingleAccountHostWithoutEnrollment(Guid workspace) : HttpMessageHandler
    {
        /// <summary>The subject of the signed-in person.</summary>
        internal const string Owner = "person-one";

        private readonly List<string> _requests = [];

        /// <summary>The one workspace in which the host serves Reviews.</summary>
        internal Guid Workspace => workspace;

        /// <summary>The method and path of every request, in the order they arrived.</summary>
        internal IReadOnlyList<string> Requests => _requests;

        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            _requests.Add($"{request.Method} {path}");
            return Task.FromResult(path == "/api/reviews/v1/catalog"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { workspaceId = workspace, owner = Owner }) }
                : new HttpResponseMessage(request.Method == HttpMethod.Get ? HttpStatusCode.NotFound
                    : path == $"/api/reviews/v1/workspaces/{workspace:D}/scans" ? HttpStatusCode.Forbidden
                    : HttpStatusCode.RequestEntityTooLarge));
        }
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
                1 when outcome != "none" => "flag",
                2 when outcome == "confirmed" => "flag",
                1 or 2 => "none",
                _ => outcome == "inconclusive" ? "inconclusive" : "observed"
            };
            int identity = number == 3 && outcome == "self" ? 1 : number;
            string text = JsonSerializer.Serialize(new
            {
                verdict,
                title = "Dispatch is ignored",
                impact = "Cancelled after dispatch",
                file = "Rules.cs",
                line = 1,
                evidence = "True for dispatched",
                control = "True for pending",
                trigger = outcome == "wrong" && number == 3 ? "Another behavior" : "Allow(true)",
                expected = "false",
                observed = "true",
                controlCase = "Allow(false)",
                controlExpected = "true",
                falsifier = "Dispatch is rejected",
                actual = outcome == "refuted" || number == 4 ? "false" : "true",
                controlActual = outcome == "control" ? "false" : "true"
            });
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    status = "completed",
                    id = "response-" + identity,
                    model = "resolved-model",
                    output = new[] { new { type = "message", content = new[] { new { type = "output_text", text } } } }
                })
            };
        }
    }
}
