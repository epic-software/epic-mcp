using System.ComponentModel;
using System.IO.Pipelines;
using Epic.Mcp;
using Epic.Mcp.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.UnitTests;

/// <summary>
/// Exercises the actual MCP handler pipeline, so it detects a lost scope or cloned result.
/// </summary>
[Property("Requirement", "failure-tracing-tools")]
public sealed class ToolBoundaryLogTests
{
    [Test]
    public async Task CallTools_LogsEpicFailuresOnceAndScopesTheSdkException(CancellationToken cancellationToken)
    {
        using var capture = new FailureLogCapture();
        var input = new Pipe();
        var output = new Pipe();
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders().AddProvider(capture);
        builder.Services.AddMcpServer().WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream())
            .WithTools<Probe>().WithToolBoundary();

        using IHost host = builder.Build();
        await host.StartAsync(cancellationToken);
        await using McpClient client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
            cancellationToken: cancellationToken);
        await client.CallToolAsync("probe_classified", new Dictionary<string, object?> { ["unknown"] = false }, cancellationToken: cancellationToken);
        await client.CallToolAsync("probe_classified", new Dictionary<string, object?> { ["unknown"] = true }, cancellationToken: cancellationToken);
        await client.CallToolAsync("probe_classified", cancellationToken: cancellationToken);
        await client.CallToolAsync("probe_throws", cancellationToken: cancellationToken);

        FailureLogCapture.Entry[] failures = capture.Entries.Where(entry => entry.Category == "Epic.Tools").ToArray();
        await Assert.That(failures.Length).IsEqualTo(3);
        await Assert.That(failures.Select(entry => entry.Event.Id).Distinct().Single()).IsEqualTo(3101);
        await Assert.That(failures.Select(entry => entry.Level).ToArray()).IsEquivalentTo(
            new[] { LogLevel.Warning, LogLevel.Error, LogLevel.Information }, CollectionOrdering.Matching);
        await Assert.That(failures[0].Cause).IsSameReferenceAs(Probe.Cause);
        await Assert.That(failures[1].Cause).IsSameReferenceAs(Probe.Cause);
        await Assert.That(failures[2].Cause).IsNull();
        await Assert.That(failures[0].Message).DoesNotContain("CUT", StringComparison.Ordinal);

        FailureLogCapture.Entry[] inside = capture.Entries.Where(entry => entry.Message == "Inside the probe.").ToArray();
        await Assert.That(inside.Select(entry => entry.Scope["Tool"]).Distinct().Single()).IsEqualTo("probe_classified");
        await Assert.That(inside.Select(entry => entry.Scope["RequestId"])).IsEquivalentTo(
            failures.Take(2).Select(entry => entry.Scope["RequestId"]), CollectionOrdering.Matching);
        FailureLogCapture.Entry sdk = await Assert.That(capture.Entries.Where(entry => entry.Event.Name == "ToolCallError")).HasSingleItem();
        await Assert.That(sdk.Scope["Tool"]).IsEqualTo("probe_throws");
        await Assert.That(sdk.Scope["RequestId"]).IsNotNull();
    }

    /// <summary>
    /// A host that serves several people asks for a log without what a client sent. The boundary then logs every failed
    /// call itself: a classified one with its code and kind, any other as unclassified, each with the described cause
    /// and without a message or an exception. The scope names a tool only when it is registered.
    /// </summary>
    [Test]
    public async Task CallTools_ServerThatDescribesCauses_LogsEveryFailedCallWithoutTheTextOfTheFailureOrOfTheClient(CancellationToken cancellationToken)
    {
        // Arrange
        using var capture = new FailureLogCapture();
        var input = new Pipe();
        var output = new Pipe();
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders().AddProvider(capture);
        builder.Services.AddEpicServer(new Implementation { Name = "probe", Version = "1" }, static cause => $"described {cause.GetType().Name}")
            .WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream()).WithTools<Probe>();
        using IHost host = builder.Build();
        await host.StartAsync(cancellationToken);
        await using McpClient client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
            cancellationToken: cancellationToken);

        // Act
        await client.CallToolAsync("probe_classified", new Dictionary<string, object?> { ["unknown"] = true }, cancellationToken: cancellationToken);
        CallToolResult unclassified = await client.CallToolAsync("probe_throws", cancellationToken: cancellationToken);
        Func<Task> unregistered = async () => await client.CallToolAsync("client-marker", cancellationToken: cancellationToken);
        await Assert.That(unregistered).ThrowsException();

        // Assert
        FailureLogCapture.Entry[] failures = capture.Entries.Where(entry => entry.Category == "Epic.Tools").ToArray();
        await Assert.That(failures.Select(entry => (entry.Event.Id, entry.Level, entry.Message, entry.Scope["Tool"]))).IsEquivalentTo(
            new (int, LogLevel, string, object?)[]
            {
                (3103, LogLevel.Error, "Tool call failed: Unknown. MOD102 OutcomeUnknown. Cause: described InvalidOperationException", "probe_classified"),
                (3104, LogLevel.Error, "Tool call failed without a classification. Tool probe_throws. Cause: described InvalidOperationException",
                    "probe_throws"),
                (3104, LogLevel.Error, "Tool call failed without a classification. Tool unknown. Cause: described McpProtocolException", "unknown")
            }, CollectionOrdering.Matching);
        await Assert.That(failures.Where(entry => entry.Cause is not null)).IsEmpty();

        // The SDK is handed the description of the failure that no tool classified, and not the failure.
        FailureLogCapture.Entry sdk = await Assert.That(capture.Entries.Where(entry =>
            entry.Event.Name == "ToolCallError" && entry.Scope["Tool"] is "probe_throws")).HasSingleItem();
        await Assert.That((unclassified.IsError, sdk.Cause?.GetType(), sdk.Cause?.Message, sdk.Cause?.InnerException))
            .IsEqualTo((true, typeof(InvalidOperationException), "described InvalidOperationException", null));

        // No scope of a call holds the name the client made up.
        await Assert.That(capture.Entries.Where(entry => entry.Scope.TryGetValue("Tool", out object? tool) && tool is "client-marker")).IsEmpty();
    }

    [McpServerToolType]
    private sealed class Probe
    {
        internal static readonly InvalidOperationException Cause = new("Storage cause", new IOException("Storage IO"));

        [McpServerTool(Name = "probe_classified")]
        [Description("Returns a classified error for the requested outcome.")]
        public static CallToolResult Classified(ILoggerFactory loggers, bool unknown)
        {
            loggers.CreateLogger("Probe").LogInformation("Inside the probe.");
            return unknown
                ? ToolResults.Error(ModuleFailure.OutcomeUnknown, new string('m', 512) + "CUT", WriteOutcome.Unknown, Cause)
                : ToolResults.Error(ModuleFailure.Unavailable, new string('m', 512) + "CUT", WriteOutcome.Rejected, Cause);
        }

        [McpServerTool(Name = "probe_throws")]
        [Description("Throws before it can build a result.")]
        public static CallToolResult Throws() => throw new InvalidOperationException("Escaped policy");
    }
}
