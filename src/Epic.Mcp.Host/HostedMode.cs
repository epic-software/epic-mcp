using Epic.Infra.Hosted.Addressing;
using Epic.Mcp.Hosting;

namespace Epic.Mcp.Host;

/// <summary>
/// Reads, once at start, whether this installation is connected to a host.
/// </summary>
internal static class HostedMode
{
    internal const string AddressVariable = "EPIC_HOSTED_URL";

    internal const string ClientIdVariable = "EPIC_HOSTED_CLIENT_ID";

    /// <summary>
    /// Reads the two settings of connected mode.
    /// </summary>
    /// <param name="readEnvironmentVariable">Reads one environment variable.</param>
    /// <returns>The settings, or <see langword="null"/> when no host is configured and Epic runs standalone.</returns>
    /// <exception cref="ModuleException">
    /// A host is configured with an address that is not an HTTPS origin, or without a client ID. Epic then does not
    /// start: falling back to standalone mode would store a person's documents where they did not ask for.
    /// </exception>
    internal static HostSettings? Read(Func<string, string?> readEnvironmentVariable)
    {
        string? configured = readEnvironmentVariable(AddressVariable)?.Trim();
        if (string.IsNullOrEmpty(configured))
        {
            return null;
        }

        if (!HostAddress.TryCreate(configured, out HostAddress? address, out string? problem))
        {
            throw new ModuleException("MOD003",
                $"{AddressVariable} must be the HTTPS address of a host, with a host name and at most a port: {problem}.");
        }

        string? clientId = readEnvironmentVariable(ClientIdVariable)?.Trim();
        return string.IsNullOrEmpty(clientId)
            ? throw new ModuleException("MOD003", $"{AddressVariable} requires {ClientIdVariable}, the client ID that the operator of the host issued.")
            : new(address, clientId);
    }
}
