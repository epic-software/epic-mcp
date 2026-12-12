using System.Text.Json;
using Epic.Mcp;
using Epic.Mcp.Hosting;

namespace Epic.Mcp.Host;

/// <summary>
/// Exposes runtime evidence only through the explicit authenticated test gate.
/// </summary>
internal static class Diagnostics
{
    /// <summary>
    /// Requires MCP_TEST_DIAGNOSTICS to equal 1 before test routes are mapped.
    /// </summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("MCP_TEST_DIAGNOSTICS") == "1";
    /// <summary>
    /// Reports selected services and initialization without treating assembly presence as availability.
    /// </summary>
    /// <param name="registry">Ready or starting composition registry.</param>
    /// <param name="httpCapabilities">The same authorized action inventory shown by the HTTP shell.</param>
    /// <returns>Diagnostic JSON projection; this is not a public production API.</returns>
    public static object Snapshot(CapabilityRegistry registry, object httpCapabilities) => new
    {
        registry.Ready,
        registry.InitializationCounts,
        registry.ServiceRegistrationCounts,
        registry.DeclaredFeatures,
        Capabilities = httpCapabilities
    };
    /// <summary>
    /// Records normal shutdown before provider disposal when the test gate supplies a path.
    /// </summary>
    /// <remarks>
    /// A shutdown count is not proof of service disposal; fixture disposal evidence is checked separately.
    /// </remarks>
    /// <param name="registry">Composition whose initialization records are included.</param>
    public static void WriteShutdown(CapabilityRegistry registry)
    {
        var path = Environment.GetEnvironmentVariable("MCP_TEST_SHUTDOWN_FILE");
        if (Enabled && path is not null)
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new { Shutdowns = 1, registry.InitializationCounts }, ModuleContract.Json) + "\r\n");
        }
    }
}
