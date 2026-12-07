using System.Collections.Concurrent;
using System.Diagnostics;
using Epic.Connectors.Ado;
using Epic.Connectors.GitHub;
using Epic.Mcp.Host;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace Epic.UnitTests;

/// <summary>
/// Verifies that traces are exported only when the standard OpenTelemetry environment asks for it.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "host-telemetry")]
public sealed class HostTelemetryTests
{
    /// <summary>
    /// The export follows the standard variables: an OTLP endpoint or exporter turns it on, and the SDK switches turn it off.
    /// </summary>
    /// <param name="variables">Environment variables as <c>NAME=value</c> pairs separated by semicolons.</param>
    /// <param name="expected">Whether traces are exported.</param>
    [Test]
    [Arguments("", false)]
    [Arguments("OTEL_SERVICE_NAME=epic", false)]
    [Arguments("OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317", true)]
    [Arguments("OTEL_EXPORTER_OTLP_TRACES_ENDPOINT=http://127.0.0.1:4318/v1/traces", true)]
    [Arguments("OTEL_TRACES_EXPORTER=otlp", true)]
    [Arguments("OTEL_TRACES_EXPORTER=OTLP;OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317", true)]
    [Arguments("OTEL_EXPORTER_OTLP_ENDPOINT= ", false)]
    [Arguments("OTEL_TRACES_EXPORTER=none;OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317", false)]
    [Arguments("OTEL_TRACES_EXPORTER=console;OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317", false)]
    [Arguments("OTEL_SDK_DISABLED=true;OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317", false)]
    [Arguments("OTEL_SDK_DISABLED=false;OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317", true)]
    public async Task IsRequested_StandardVariables_DecideWhetherTracesAreExported(string variables, bool expected)
    {
        // Arrange
        Func<string, string?> environment = Environment(variables);

        // Act
        bool actual = HostTelemetry.IsRequested(environment);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>
    /// Without a request nothing is registered, so the host carries no trace pipeline at all.
    /// </summary>
    [Test]
    public async Task AddIfRequested_NothingConfigured_RegistersNothing()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        bool added = HostTelemetry.AddIfRequested(services, Environment(""), "1.4.0");

        // Assert
        await Assert.That(added).IsFalse();
        await Assert.That(services).IsEmpty();
    }

    /// <summary>
    /// With a collector named, activities of both connectors and of the protocol are recorded, and those of another library are not.
    /// </summary>
    /// <remarks>
    /// The test runner listens to every activity source itself, so the test asks the trace pipeline which
    /// activities it was handed. The pipeline is closed before an activity ends, so nothing is sent anywhere.
    /// </remarks>
    [Test]
    public async Task AddIfRequested_CollectorNamed_RecordsTheConnectorAndProtocolActivities()
    {
        // Arrange
        var services = new ServiceCollection();
        var recorder = new Recorder();
        using var ado = new ActivitySource(AdoConnector.ActivitySourceName);
        using var gitHub = new ActivitySource(GitHubConnector.ActivitySourceName);
        using var protocol = new ActivitySource(HostTelemetry.ProtocolSource);
        using var foreign = new ActivitySource("Another.Library");
        Activity? ambient = Activity.Current;
        var started = new List<Activity?>();

        // Act
        bool added = HostTelemetry.AddIfRequested(services, Environment("OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:9"), "1.4.0");
        services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(recorder));
        await using (ServiceProvider provider = services.BuildServiceProvider())
        {
            _ = provider.GetRequiredService<TracerProvider>();
            foreach (ActivitySource source in new[] { ado, gitHub, protocol, foreign })
            {
                // Each activity starts a trace of its own, whatever the runner has in progress.
                Activity.Current = null;
                started.Add(source.StartActivity("probe"));
            }

            Activity.Current = ambient;
        }

        foreach (Activity? activity in started)
        {
            activity?.Dispose();
        }

        Activity.Current = ambient;
        // Other tests may run a connector meanwhile, so only the activities started here count.
        IEnumerable<string> recorded = started.OfType<Activity>().Where(recorder.Started.Contains).Select(activity => activity.Source.Name);

        // Assert
        await Assert.That(added).IsTrue();
        await Assert.That(recorded.Order(StringComparer.Ordinal)).IsEquivalentTo(
            new[] { AdoConnector.ActivitySourceName, GitHubConnector.ActivitySourceName, HostTelemetry.ProtocolSource }.Order(StringComparer.Ordinal),
            CollectionOrdering.Matching);
    }

    private static Func<string, string?> Environment(string variables)
    {
        var values = variables.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
        return name => values.GetValueOrDefault(name);
    }

    private sealed class Recorder : BaseProcessor<Activity>
    {
        internal ConcurrentQueue<Activity> Started { get; } = new();

        public override void OnStart(Activity data) => Started.Enqueue(data);
    }
}
