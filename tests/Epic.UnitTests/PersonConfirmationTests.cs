using System.IO.Pipelines;
using System.Text.Json;
using Epic.Mcp;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.UnitTests;

/// <summary>
/// Verifies that a tool asks the person its yes or no question through the client on both protocol revisions,
/// and that a client which cannot ask is told apart from a person who said no.
/// </summary>
[Property("Requirement", "mcp-person-confirmation")]
public sealed class PersonConfirmationTests
{
    private const string Handshake = "2025-11-25";
    private const string PerRequest = "2026-07-28";
    private const string Question = "Link the workspace Payments to this chat?";

    /// <summary>
    /// The person reads the question in the client, and accepting it is the yes, on both revisions.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [Arguments(Handshake)]
    [Arguments(PerRequest)]
    public async Task AskAsync_PersonAccepts_AnswersYes(string protocolVersion, CancellationToken cancellationToken)
    {
        // Arrange
        await using Probe probe = await Probe.StartAsync(protocolVersion, "accept", cancellationToken);

        // Act
        string actual = await probe.AskAsync(cancellationToken);

        // Assert
        await Assert.That(actual).IsEqualTo(nameof(PersonAnswer.Yes));
        await Assert.That(probe.Asked).IsEquivalentTo(new[] { Question }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Declining the question and dismissing it without a choice are both a no.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    /// <param name="action">What the person did with the question.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [Arguments(Handshake, "decline")]
    [Arguments(Handshake, "cancel")]
    [Arguments(PerRequest, "decline")]
    [Arguments(PerRequest, "cancel")]
    public async Task AskAsync_PersonDeclinesOrDismisses_AnswersNo(string protocolVersion, string action, CancellationToken cancellationToken)
    {
        // Arrange
        await using Probe probe = await Probe.StartAsync(protocolVersion, action, cancellationToken);

        // Act
        string actual = await probe.AskAsync(cancellationToken);

        // Assert
        await Assert.That(actual).IsEqualTo(nameof(PersonAnswer.No));
        await Assert.That(probe.Asked).HasSingleItem();
    }

    /// <summary>
    /// A client that declared no elicitation is not asked, and the tool learns that nobody could answer.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [Arguments(Handshake)]
    [Arguments(PerRequest)]
    public async Task AskAsync_ClientWithoutElicitation_AnswersCannotAsk(string protocolVersion, CancellationToken cancellationToken)
    {
        // Arrange
        await using Probe probe = await Probe.StartAsync(protocolVersion, null, cancellationToken);

        // Act
        string actual = await probe.AskAsync(cancellationToken);

        // Assert
        await Assert.That(actual).IsEqualTo(nameof(PersonAnswer.CannotAsk));
        await Assert.That(probe.Runs).IsEqualTo(1);
    }

    /// <summary>
    /// On the 2026-07-28 revision the tool returns an input-required result and runs again with the answer; on
    /// 2025-11-25 it waits for the answer in one run.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    /// <param name="expected">How many times the tool runs for one call.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [Arguments(Handshake, 1)]
    [Arguments(PerRequest, 2)]
    public async Task AskAsync_EachRevision_UsesItsOwnWayToAsk(string protocolVersion, int expected, CancellationToken cancellationToken)
    {
        // Arrange
        await using Probe probe = await Probe.StartAsync(protocolVersion, "accept", cancellationToken);

        // Act
        await probe.AskAsync(cancellationToken);

        // Assert
        await Assert.That(probe.Runs).IsEqualTo(expected);
    }

    /// <summary>
    /// An answer the client sends for another question is not taken; the person is asked the current question.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    public async Task AskAsync_AnswerToAnotherQuestion_AsksAgain(CancellationToken cancellationToken)
    {
        // Arrange
        await using Probe probe = await Probe.StartAsync(PerRequest, "accept", cancellationToken);
        var stale = new CallToolRequestParams
        {
            Name = Probe.ToolName,
            RequestState = "epic/confirmation:0000",
            InputResponses = new Dictionary<string, InputResponse>
            {
                [PersonConfirmation.InputKey] = InputResponse.FromElicitResult(new ElicitResult { Action = "accept" })
            }
        };

        // Act
        Func<Task> act = () => probe.Client.CallToolAsync(stale, cancellationToken).AsTask();

        // Assert
        await Assert.That(act).ThrowsNothing();
        await Assert.That(probe.Asked).IsEquivalentTo(new[] { Question }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// A question without text is a programming error and is refused before the client is reached.
    /// </summary>
    /// <param name="question">The blank question.</param>
    [Test]
    [Arguments("")]
    [Arguments(" ")]
    public async Task AskAsync_BlankQuestion_Throws(string question)
    {
        // Arrange
        await using var server = McpServer.Create(new StreamServerTransport(Stream.Null, Stream.Null, "test"), new McpServerOptions());
        var request = new RequestContext<CallToolRequestParams>(server, new JsonRpcRequest { Id = new RequestId(1), Method = "tools/call" },
            new CallToolRequestParams { Name = "probe" });

        // Act
        Func<Task> act = () => PersonConfirmation.AskAsync(request, question, CancellationToken.None).AsTask();

        // Assert
        await Assert.That(act).Throws<ArgumentException>();
    }

    /// <summary>
    /// Serves one tool that asks the fixed question and returns the answer, to a client that answers as told.
    /// </summary>
    private sealed class Probe : IAsyncDisposable
    {
        internal const string ToolName = "probe_confirm";

        private readonly McpServer _server;
        private readonly Task _running;
        private readonly CancellationTokenSource _stop = new();
        private readonly List<string> _asked = [];
        private int _runs;

        private Probe(McpServer server)
        {
            _server = server;
            _running = server.RunAsync(_stop.Token);
        }

        internal McpClient Client { get; private set; } = null!;

        internal IReadOnlyList<string> Asked => _asked;

        internal int Runs => Volatile.Read(ref _runs);

        internal static async Task<Probe> StartAsync(string protocolVersion, string? action, CancellationToken cancellationToken)
        {
            var input = new Pipe();
            var output = new Pipe();
            Probe? probe = null;
            var tool = McpServerTool.Create(async (RequestContext<CallToolRequestParams> request, CancellationToken token) =>
            {
                Interlocked.Increment(ref probe!._runs);
                return (await PersonConfirmation.AskAsync(request, Question, token)).ToString();
            }, new McpServerToolCreateOptions { Name = ToolName });
            var server = McpServer.Create(new StreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream(), "probe"),
                new McpServerOptions { ToolCollection = [tool] });
            probe = new Probe(server);
            var options = new McpClientOptions { ProtocolVersion = protocolVersion };
            if (action is not null)
            {
                options.Capabilities = new ClientCapabilities { Elicitation = new ElicitationCapability { Form = new() } };
                options.Handlers = new McpClientHandlers
                {
                    ElicitationHandler = (request, _) =>
                    {
                        lock (probe._asked)
                        {
                            probe._asked.Add(request?.Message ?? "");
                        }

                        return ValueTask.FromResult(new ElicitResult { Action = action });
                    }
                };
            }

            probe.Client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()), options,
                cancellationToken: cancellationToken);
            return probe;
        }

        internal async Task<string> AskAsync(CancellationToken cancellationToken)
        {
            CallToolResult result = await Client.CallToolAsync(ToolName, cancellationToken: cancellationToken);
            await Assert.That(result.IsError == true).IsFalse().Because(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
            string text = result.Content.OfType<TextContentBlock>().Single().Text;
            return text.StartsWith('"') ? JsonSerializer.Deserialize<string>(text)! : text;
        }

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            await _stop.CancelAsync();
            try
            {
                await _running;
            }
            catch (OperationCanceledException)
            {
                // The server stops when its run is cancelled.
            }

            await _server.DisposeAsync();
            _stop.Dispose();
        }
    }
}
