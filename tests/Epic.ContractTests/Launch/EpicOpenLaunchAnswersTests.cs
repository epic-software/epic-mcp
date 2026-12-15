using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Mcp.Launch;
using Epic.Modules.Workspace;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.Launch;

/// <summary>
/// Verifies over the wire that the tool that opens the app carries the answers of the view it opens, only to a
/// client that displays the app, and that the answers never cost the launch.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class EpicOpenLaunchAnswersTests
{
    // The longest a test waits for the server, measured on the clock of the machine and not on the clock of the launch.
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(10);

    // The clock of the tests stands at its first moment unless a test moves it.
    private const string Answered = """
        {"readAt":"2000-01-01T00:00:00+00:00","answers":[
        {"tool":"index_catalog","arguments":{"storage":"local"},"result":{"content":[],"structuredContent":{"indexes":["notes"]}}}]}
        """;

    /// <summary>
    /// A client that displays the app gets the answers of the opened view and the moment of the reads in the metadata
    /// of the launch, where the app reads them.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task OpenEpic_IndexViewForAClientWithApps_CarriesTheAnswersOfThatViewInItsMetadata(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await StartAsync(apps: true, new FixedAnswers("index"), new FakeTimeProvider(), cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        JsonNode? carried = actual.Meta?[AppLaunchAnswers.MetaKey];
        await Assert.That(JsonNode.DeepEquals(carried, JsonNode.Parse(Answered))).IsTrue().Because($"The launch carried {carried?.ToJsonString()}");
    }

    /// <summary>
    /// The answers are for the app alone: the text and the structured content of the launch, which a client hands to
    /// the model, are those of a launch without answers.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task OpenEpic_IndexViewWithAnswers_HasTheContentOfALaunchWithoutAnswers(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire plain = await StartAsync(apps: true, new FixedAnswers("designer"), new FakeTimeProvider(), cancellationToken);
        CallToolResult expected = await plain.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);
        await using WorkspaceWire wire = await StartAsync(apps: true, new FixedAnswers("index"), new FakeTimeProvider(), cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        await Assert.That((WorkspaceWire.Text(actual), actual.StructuredContent!.Value.GetRawText()))
            .IsEqualTo((WorkspaceWire.Text(expected), expected.StructuredContent!.Value.GetRawText()));
    }

    /// <summary>
    /// The source gets the workspace that the launch selected, so it answers for the workspace the view shows. The
    /// call names no workspace: the launch selects the only one of the installation.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task OpenEpic_IndexViewThatSelectsTheOnlyWorkspace_GivesTheSourceThatWorkspace(CancellationToken cancellationToken)
    {
        // Arrange
        var answers = new FixedAnswers("index");
        await using WorkspaceWire wire = await StartAsync(apps: true, answers, new FakeTimeProvider(), cancellationToken);

        // Act
        await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        await Assert.That(answers.Selected).IsEqualTo(WorkspaceWire.Workspace);
    }

    /// <summary>
    /// A client that displays no app has nothing that reads the answers, so the reads are not made for it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task OpenEpic_IndexViewForAClientWithoutApps_MakesNoReadsAndCarriesNoAnswers(CancellationToken cancellationToken)
    {
        // Arrange
        var answers = new FixedAnswers("index");
        await using WorkspaceWire wire = await StartAsync(apps: false, answers, new FakeTimeProvider(), cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        await Assert.That((actual.Meta?[AppLaunchAnswers.MetaKey]?.ToJsonString(), answers.Reads)).IsEqualTo((null, 0));
    }

    /// <summary>
    /// Only the view that opens is answered: the source of another view is not asked.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task OpenEpic_IndexViewWithASourceOfAnotherView_DoesNotAskThatSource(CancellationToken cancellationToken)
    {
        // Arrange
        var answers = new FixedAnswers("designer");
        await using WorkspaceWire wire = await StartAsync(apps: true, answers, new FakeTimeProvider(), cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        await Assert.That((actual.Meta?[AppLaunchAnswers.MetaKey]?.ToJsonString(), answers.Reads)).IsEqualTo((null, 0));
    }

    /// <summary>
    /// The Workspace view starts from the entry in the result itself, so its launch asks no source.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task OpenEpic_WorkspaceView_AsksNoSource(CancellationToken cancellationToken)
    {
        // Arrange
        var answers = new FixedAnswers("workspace");
        await using WorkspaceWire wire = await StartAsync(apps: true, answers, new FakeTimeProvider(), cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "workspace" }, cancellationToken);

        // Assert
        await Assert.That((actual.Meta?[AppLaunchAnswers.MetaKey]?.ToJsonString(), answers.Reads)).IsEqualTo((null, 0));
    }

    /// <summary>
    /// The answers are an addition to a launch that succeeded. A source that fails costs its remaining answers and
    /// not the launch, which carries the answers it had.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task OpenEpic_SourceThatFailsAfterItsFirstAnswer_OpensWithThatAnswer(CancellationToken cancellationToken)
    {
        // Arrange
        var answers = new FixedAnswers("index", _ => Task.FromException(new InvalidOperationException("The storage is gone.")));
        await using WorkspaceWire wire = await StartAsync(apps: true, answers, new FakeTimeProvider(), cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);

        // Assert
        await Assert.That((actual.IsError == true, actual.Meta?[AppLaunchAnswers.MetaKey]?["answers"]?.AsArray().Count)).IsEqualTo((false, 1));
    }

    /// <summary>
    /// The launch waits five seconds for the answers. A source that takes longer is left, and the launch opens with
    /// the answers it had by then.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task OpenEpic_SourceThatDoesNotFinishWithinFiveSeconds_OpensWithTheAnswersItHad(CancellationToken cancellationToken)
    {
        // Arrange
        var clock = new FakeTimeProvider();
        var answers = new FixedAnswers("index", waiting => Task.Delay(Timeout.InfiniteTimeSpan, waiting));
        await using WorkspaceWire wire = await StartAsync(apps: true, answers, clock, cancellationToken);
        Task<CallToolResult> launch = wire.CallAsync("epic_open", new() { ["module"] = "index" }, cancellationToken);
        await answers.GaveItsAnswer.WaitAsync(s_bound, cancellationToken);

        // Act
        clock.Advance(TimeSpan.FromSeconds(5));
        CallToolResult actual = await launch.WaitAsync(s_bound, cancellationToken);

        // Assert
        await Assert.That((actual.IsError == true, actual.Meta?[AppLaunchAnswers.MetaKey]?["answers"]?.AsArray().Count)).IsEqualTo((false, 1));
    }

    // The Workspace tools of a host that enables the Workspace and Index views, with one source of answers and a clock.
    private static Task<WorkspaceWire> StartAsync(bool apps, FixedAnswers answers, FakeTimeProvider clock, CancellationToken cancellationToken) =>
        WorkspaceWire.StartAsync(apps: apps, cancellationToken: cancellationToken, overrides: services =>
        {
            services.AddSingleton(new EpicAppModules(["workspace", "index"], null));
            services.AddSingleton<IAppLaunchAnswers>(answers);
            services.AddSingleton<TimeProvider>(clock);
        });

    // Gives one fixed answer, then does what the test says, and records how it was asked.
    private sealed class FixedAnswers(string view, Func<CancellationToken, Task>? afterItsAnswer = null) : IAppLaunchAnswers
    {
        private readonly TaskCompletionSource _gaveItsAnswer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;

        internal int Reads => Volatile.Read(ref _reads);

        internal Guid? Selected { get; private set; }

        internal Task GaveItsAnswer => _gaveItsAnswer.Task;

        public string View => view;

        public async IAsyncEnumerable<AppLaunchAnswer> ReadAsync(Guid? workspaceId, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _reads);
            Selected = workspaceId;
            JsonElement listed = JsonSerializer.SerializeToElement(new { indexes = new[] { "notes" } });
            yield return new("index_catalog", new JsonObject { ["storage"] = "local" },
                new CallToolResult { StructuredContent = listed, Content = [new TextContentBlock { Text = listed.GetRawText() }] });
            _gaveItsAnswer.TrySetResult();
            if (afterItsAnswer is not null)
            {
                await afterItsAnswer(cancellationToken);
            }
        }
    }
}
