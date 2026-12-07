using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Epic.Mcp.Host;

/// <summary>
/// Exports the traces of the host over OTLP when the standard OpenTelemetry environment asks for it.
/// </summary>
/// <remarks>
/// Off by default. Without a request nothing is registered, so no activity source has a listener and starting an
/// activity stays free. Only traces are exported: logs keep going to standard error, and nothing is ever
/// written to standard output, which carries the protocol.
/// </remarks>
internal static class HostTelemetry
{
    /// <summary>
    /// Matches the activity sources of this code base, such as the Azure DevOps and GitHub connectors.
    /// </summary>
    internal const string EpicSources = "Epic.*";

    /// <summary>
    /// The activity source of the MCP SDK, whose request activities continue the trace a client sends in <c>_meta</c>.
    /// </summary>
    internal const string ProtocolSource = "Experimental.ModelContextProtocol";

    /// <summary>
    /// Decides whether the environment asks for a trace export.
    /// </summary>
    /// <param name="environment">Reads one environment variable; returns null when it is not set.</param>
    /// <returns>
    /// True when <c>OTEL_TRACES_EXPORTER</c> is <c>otlp</c>, or is not set while <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>
    /// or <c>OTEL_EXPORTER_OTLP_TRACES_ENDPOINT</c> names a collector. <c>OTEL_SDK_DISABLED=true</c> and any other
    /// exporter, including <c>none</c>, leave tracing off.
    /// </returns>
    internal static bool IsRequested(Func<string, string?> environment)
    {
        if (Is(environment("OTEL_SDK_DISABLED"), "true"))
        {
            return false;
        }

        string? exporter = environment("OTEL_TRACES_EXPORTER")?.Trim();
        return string.IsNullOrEmpty(exporter)
            ? !string.IsNullOrWhiteSpace(environment("OTEL_EXPORTER_OTLP_ENDPOINT"))
                || !string.IsNullOrWhiteSpace(environment("OTEL_EXPORTER_OTLP_TRACES_ENDPOINT"))
            : Is(exporter, "otlp");
    }

    /// <summary>
    /// Registers the trace export when the environment asks for it, and nothing otherwise.
    /// </summary>
    /// <param name="services">Host-owned collection.</param>
    /// <param name="environment">Reads one environment variable; returns null when it is not set.</param>
    /// <param name="version">The version of this host, reported as the service version.</param>
    /// <returns>True when the export was registered.</returns>
    internal static bool AddIfRequested(IServiceCollection services, Func<string, string?> environment, string version)
    {
        if (!IsRequested(environment))
        {
            return false;
        }

        services.AddOpenTelemetry()
            .ConfigureResource(resource =>
            {
                // OTEL_SERVICE_NAME is read by the SDK itself; a name set here would replace it.
                if (string.IsNullOrWhiteSpace(environment("OTEL_SERVICE_NAME")))
                {
                    resource.AddService(ServerIdentity.Name, serviceVersion: version);
                }
            })
            // The exporter takes its endpoint, protocol, headers and timeout from the OTEL_EXPORTER_OTLP_* variables.
            .WithTracing(tracing => tracing.AddSource(EpicSources, ProtocolSource).AddOtlpExporter());
        return true;
    }

    private static bool Is(string? value, string expected) =>
        string.Equals(value?.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}
