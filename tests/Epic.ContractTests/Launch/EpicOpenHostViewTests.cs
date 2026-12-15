using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Mcp.Launch;
using Epic.Modules.Workspace;
using Epic.Testing;
using Epic.UnitTests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.Launch;

/// <summary>
/// Verifies over the wire that the tool that opens the app hands the app the host it may read from and a view ticket,
/// only to a client that displays the app and only for the view whose data the host keeps, and that the access never
/// costs the launch.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class EpicOpenHostViewTests
{
    private const string Origin = "https://epic.test";
    private const string Ticket = "view-ticket_0123456789abcdefghij";
    private static readonly DateTimeOffset s_expiresAt = new(2026, 12, 15, 11, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(10);

    /// <summary>
    /// A client that displays the app gets the origin of the host, the ticket and its expiry in the metadata of the
    /// launch of the Index view, where the app reads them.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_IndexViewForAClientWithApps_CarriesTheOriginTheTicketAndTheExpiry(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await StartAsync(apps: true, HostView.Giving("index"), cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        JsonNode? carried = actual.Meta?[AppHostView.MetaKey];
        JsonNode expected = JsonNode.Parse("""{"origin":"https://epic.test","ticket":"view-ticket_0123456789abcdefghij","expiresAt":"2026-12-15T11:00:00+00:00"}""")!;
        await Assert.That(JsonNode.DeepEquals(carried, expected)).IsTrue().Because($"The launch carried {carried?.ToJsonString()}");
    }

    /// <summary>
    /// The access is for the app alone: the text and the structured content of the launch, which a client hands to the
    /// model, are those of a launch without it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_IndexViewWithAccess_HasTheContentOfALaunchWithoutIt(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire plain = await StartAsync(apps: true, hostView: null, cancellationToken: cancellationToken);
        CallToolResult expected = await plain.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);
        await using WorkspaceWire wire = await StartAsync(apps: true, HostView.Giving("index"), cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        await Assert.That((WorkspaceWire.Text(actual), actual.StructuredContent!.Value.GetRawText()))
            .IsEqualTo((WorkspaceWire.Text(expected), expected.StructuredContent!.Value.GetRawText()));
    }

    /// <summary>
    /// An installation that registers no access, as a standalone one does, opens the Index view without the member.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task OpenEpic_InstallationWithoutAHost_CarriesNoMember(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await StartAsync(apps: true, hostView: null, cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        await Assert.That((actual.IsError == true, actual.Meta?[AppHostView.MetaKey]?.ToJsonString())).IsEqualTo((false, (string?)null));
    }

    /// <summary>
    /// A client that displays no app has nothing that reads from the host, so no ticket is asked for it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_IndexViewForAClientWithoutApps_AsksForNoAccessAndCarriesNone(CancellationToken cancellationToken)
    {
        // Arrange
        var hostView = HostView.Giving("index");
        await using WorkspaceWire wire = await StartAsync(apps: false, hostView, cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        await Assert.That((actual.Meta?[AppHostView.MetaKey]?.ToJsonString(), hostView.Asked)).IsEqualTo(((string?)null, 0));
    }

    /// <summary>
    /// The Workspace view reads nothing from a host, so its launch asks for no ticket.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_WorkspaceView_AsksForNoAccessAndCarriesNone(CancellationToken cancellationToken)
    {
        // Arrange
        var hostView = HostView.Giving("workspace");
        await using WorkspaceWire wire = await StartAsync(apps: true, hostView, cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "workspace" }, cancellationToken);

        // Assert
        await Assert.That((actual.Meta?[AppHostView.MetaKey]?.ToJsonString(), hostView.Asked)).IsEqualTo(((string?)null, 0));
    }

    /// <summary>
    /// Only the source of the view that opens is asked.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_IndexViewWithASourceOfAnotherView_AsksThatSourceNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var hostView = HostView.Giving("designer");
        await using WorkspaceWire wire = await StartAsync(apps: true, hostView, cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        await Assert.That((actual.Meta?[AppHostView.MetaKey]?.ToJsonString(), hostView.Asked)).IsEqualTo(((string?)null, 0));
    }

    /// <summary>
    /// A source that has no access to give, because the host issues no tickets or nobody is signed in, leaves the
    /// launch without the member.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_SourceWithoutAccess_OpensWithoutTheMember(CancellationToken cancellationToken)
    {
        // Arrange
        var hostView = new HostView("index", _ => ValueTask.FromResult<AppHostAccess?>(null));
        await using WorkspaceWire wire = await StartAsync(apps: true, hostView, cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        await Assert.That((actual.IsError == true, actual.Meta?[AppHostView.MetaKey]?.ToJsonString())).IsEqualTo((false, (string?)null));
    }

    /// <summary>
    /// A source that fails costs the access and not the launch.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_SourceThatFails_OpensWithoutTheMember(CancellationToken cancellationToken)
    {
        // Arrange
        var hostView = new HostView("index", _ => ValueTask.FromException<AppHostAccess?>(new InvalidOperationException("The host is gone.")));
        await using WorkspaceWire wire = await StartAsync(apps: true, hostView, cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        await Assert.That((actual.IsError == true, actual.Meta?[AppHostView.MetaKey]?.ToJsonString())).IsEqualTo((false, (string?)null));
    }

    /// <summary>
    /// The launch waits five seconds for the access, also for a source that never observes the cancellation, and then
    /// opens without it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_SourceThatDoesNotFinishWithinFiveSeconds_OpensWithoutTheMember(CancellationToken cancellationToken)
    {
        // Arrange
        var clock = new FakeTimeProvider();
        var never = new TaskCompletionSource<AppHostAccess?>();
        var hostView = new HostView("index", _ => new ValueTask<AppHostAccess?>(never.Task));
        await using WorkspaceWire wire = await StartAsync(apps: true, hostView, clock: clock, cancellationToken: cancellationToken);
        Task<CallToolResult> launch = wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);
        await hostView.WasAsked.WaitAsync(s_bound, cancellationToken);

        // Act
        clock.Advance(TimeSpan.FromSeconds(5));
        CallToolResult actual = await launch.WaitAsync(s_bound, cancellationToken);

        // Assert
        await Assert.That((actual.IsError == true, actual.Meta?[AppHostView.MetaKey]?.ToJsonString())).IsEqualTo((false, (string?)null));
    }

    /// <summary>
    /// The answers and the access share one budget: when the answers and the access both hang, five seconds end both,
    /// and the launch opens with the answers it had and without the access.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_AnswersAndAccessThatBothHang_OpenAfterOneBudget(CancellationToken cancellationToken)
    {
        // Arrange
        var clock = new FakeTimeProvider();
        var hostView = new HostView("index", async waiting =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, waiting);
            return null;
        });
        var answers = new HangingAnswers();
        await using WorkspaceWire wire = await StartAsync(apps: true, hostView, answers, clock, cancellationToken);
        Task<CallToolResult> launch = wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);
        await Task.WhenAll(hostView.WasAsked, answers.GaveItsAnswer).WaitAsync(s_bound, cancellationToken);

        // Act
        clock.Advance(TimeSpan.FromSeconds(5));
        CallToolResult actual = await launch.WaitAsync(s_bound, cancellationToken);

        // Assert
        await Assert.That((actual.Meta?[AppLaunchAnswers.MetaKey]?["answers"]?.AsArray().Count, actual.Meta?[AppHostView.MetaKey]?.ToJsonString()))
            .IsEqualTo(((int?)1, (string?)null));
    }

    /// <summary>
    /// The access arrives in time while the answers run out of their five seconds: the launch carries the access and
    /// the answers that were gathered by then.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_AccessInTimeAndAnswersThatHang_CarriesTheAccessAndTheAnswersGathered(CancellationToken cancellationToken)
    {
        // Arrange
        var clock = new FakeTimeProvider();
        var hostView = HostView.Giving("index");
        var answers = new HangingAnswers();
        await using WorkspaceWire wire = await StartAsync(apps: true, hostView, answers, clock, cancellationToken);
        Task<CallToolResult> launch = wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);
        await Task.WhenAll(hostView.WasAsked, answers.GaveItsAnswer).WaitAsync(s_bound, cancellationToken);

        // Act
        clock.Advance(TimeSpan.FromSeconds(5));
        CallToolResult actual = await launch.WaitAsync(s_bound, cancellationToken);

        // Assert
        await Assert.That((actual.Meta?[AppLaunchAnswers.MetaKey]?["answers"]?.AsArray().Count, actual.Meta?[AppHostView.MetaKey]?["ticket"]?.GetValue<string>()))
            .IsEqualTo(((int?)1, (string?)Ticket));
    }

    /// <summary>
    /// The log of a failure names the view and the kind of the failure, and not its message, which can quote a host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_SourceThatFails_LogsTheViewAndTheKindOfTheFailure(CancellationToken cancellationToken)
    {
        // Arrange
        var log = new FailureLogCapture();
        var hostView = new HostView("index", _ => ValueTask.FromException<AppHostAccess?>(new InvalidOperationException($"Ticket {Ticket} was refused.")));
        await using WorkspaceWire wire = await StartAsync(apps: true, hostView, log: log, cancellationToken: cancellationToken);

        // Act
        await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        FailureLogCapture.Entry entry = await Assert.That(log.Entries.Where(entry => entry.Event.Id == 3109)).HasSingleItem();
        await Assert.That((entry.Message, entry.Cause)).IsEqualTo(
            ("The access of the index view to the host could not be opened (InvalidOperationException). The launch opens without it.", (Exception?)null));
    }

    /// <summary>
    /// No line that Epic logs about a launch names the ticket, at any level: not when the launch carries it, and not
    /// when a source fails with a message that holds it. The trace of whole messages that the MCP SDK writes at its
    /// own Trace level, which is off by default, is not a log of Epic and is left out.
    /// </summary>
    /// <param name="fails">Whether the source fails with a message that holds the ticket.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OpenEpic_Launch_WritesTheTicketToNoLogLine(bool fails, CancellationToken cancellationToken)
    {
        // Arrange
        var log = new FailureLogCapture();
        HostView hostView = fails
            ? new HostView("index", _ => ValueTask.FromException<AppHostAccess?>(new InvalidOperationException($"Ticket {Ticket} was refused.")))
            : HostView.Giving("index");
        await using WorkspaceWire wire = await StartAsync(apps: true, hostView, log: log, cancellationToken: cancellationToken);

        // Act
        await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        IEnumerable<FailureLogCapture.Entry> epic = log.Entries.Where(entry => !entry.Category.StartsWith("ModelContextProtocol", StringComparison.Ordinal));
        await Assert.That(string.Join('\n', epic.Select(entry => $"{entry.Message} {entry.Cause}"))).DoesNotContain(Ticket);
    }

    /// <summary>
    /// When the caller cancels the launch while the ticket is asked for, the server passes the cancellation on to the
    /// request for the ticket. The clock of the launch does not move, so only the cancellation of the caller can end it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_CallerCancelsWhileTheTicketIsAskedFor_CancelsTheRequestForTheTicket(CancellationToken cancellationToken)
    {
        // Arrange
        var source = new WaitingHostView();
        await using WorkspaceWire wire = await StartAsync(apps: true, source.HostView, cancellationToken: cancellationToken);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ = wire.CallAsync("epic_open", new() { ["module"] = "index" }, caller.Token);
        await source.HostView.WasAsked.WaitAsync(s_bound, cancellationToken);

        // Act
        await caller.CancelAsync();

        // Assert
        await Assert.That(async () => await source.Cancelled.WaitAsync(s_bound, cancellationToken)).ThrowsNothing();
    }

    /// <summary>
    /// A cancellation of the caller is neither a request that took too long nor one that failed, so neither is logged.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_CallerCancelsWhileTheTicketIsAskedFor_LogsNoCutAndNoFailure(CancellationToken cancellationToken)
    {
        // Arrange
        var log = new FailureLogCapture();
        var source = new WaitingHostView();
        await using WorkspaceWire wire = await StartAsync(apps: true, source.HostView, log: log, cancellationToken: cancellationToken);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ = wire.CallAsync("epic_open", new() { ["module"] = "index" }, caller.Token);
        await source.HostView.WasAsked.WaitAsync(s_bound, cancellationToken);

        // Act
        await caller.CancelAsync();
        await source.Cancelled.WaitAsync(s_bound, cancellationToken);
        bool logged = await LogsWithinAsync(log, TimeSpan.FromSeconds(1), cancellationToken);

        // Assert
        await Assert.That(logged).IsFalse();
    }

    // Looks for a line about a cut or a failed access for at most the given time, so a line that a fault writes just
    // after the cancellation is still found and the test never waits without end.
    private static async Task<bool> LogsWithinAsync(FailureLogCapture log, TimeSpan bound, CancellationToken cancellationToken)
    {
        DateTimeOffset until = DateTimeOffset.UtcNow + bound;
        while (DateTimeOffset.UtcNow < until)
        {
            if (log.Entries.Any(entry => entry.Event.Id is 3108 or 3109))
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
        }

        return log.Entries.Any(entry => entry.Event.Id is 3108 or 3109);
    }

    // A source of access that waits until its request is cancelled and tells when that happened.
    private sealed class WaitingHostView
    {
        private readonly TaskCompletionSource _cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal WaitingHostView() => HostView = new HostView("index", async waiting =>
        {
            using CancellationTokenRegistration noted = waiting.Register(() => _cancelled.TrySetResult());
            await Task.Delay(Timeout.InfiniteTimeSpan, waiting);
            return null;
        });

        internal HostView HostView { get; }

        internal Task Cancelled => _cancelled.Task;
    }

    // The Workspace tools of a host that enables the Workspace and Index views, with a source of access, a source of
    // answers, a clock and a log of every level, as a test needs them.
    private static Task<WorkspaceWire> StartAsync(bool apps, HostView? hostView, IAppLaunchAnswers? answers = null, FakeTimeProvider? clock = null,
        CancellationToken cancellationToken = default, FailureLogCapture? log = null) =>
        WorkspaceWire.StartAsync(apps: apps, cancellationToken: cancellationToken, overrides: services =>
        {
            services.AddSingleton(new EpicAppModules(["workspace", "index"], null, IndexConnected: true));
            if (hostView is not null)
            {
                services.AddSingleton<IAppHostView>(hostView);
            }

            if (answers is not null)
            {
                services.AddSingleton(answers);
            }

            services.AddSingleton<TimeProvider>(clock ?? new FakeTimeProvider());
            if (log is not null)
            {
                services.AddSingleton<ILoggerProvider>(log);
                services.Configure<LoggerFilterOptions>(options => options.MinLevel = LogLevel.Trace);
            }
        });

    // Opens as the test says and records how often it was asked.
    private sealed class HostView(string view, Func<CancellationToken, ValueTask<AppHostAccess?>> open) : IAppHostView
    {
        private readonly TaskCompletionSource _wasAsked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _asked;

        internal int Asked => Volatile.Read(ref _asked);

        internal Task WasAsked => _wasAsked.Task;

        public string View => view;

        internal static HostView Giving(string view) =>
            new(view, _ => ValueTask.FromResult<AppHostAccess?>(new AppHostAccess(Origin, Ticket, s_expiresAt)));

        public ValueTask<AppHostAccess?> OpenAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _asked);
            _wasAsked.TrySetResult();
            return open(cancellationToken);
        }
    }

    // Gives one answer of the Index view and then waits until the read is cancelled.
    private sealed class HangingAnswers : IAppLaunchAnswers
    {
        private readonly TaskCompletionSource _gaveItsAnswer = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task GaveItsAnswer => _gaveItsAnswer.Task;

        public string View => "index";

        public async IAsyncEnumerable<AppLaunchAnswer> ReadAsync(Guid? workspaceId, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            JsonElement listed = JsonSerializer.SerializeToElement(new { indexes = Array.Empty<string>() });
            yield return new("index_catalog", new JsonObject(), new CallToolResult { StructuredContent = listed, Content = [] });
            _gaveItsAnswer.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }
}
