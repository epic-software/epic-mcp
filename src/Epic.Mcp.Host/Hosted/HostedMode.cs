using Epic.Infra.Hosted.Addressing;
using Epic.Mcp.Hosting;

namespace Epic.Mcp.Host.Hosted;

/// <summary>
/// Reads, once at start, whether this installation is connected to a host.
/// </summary>
internal static class HostedMode
{
    internal const string AddressVariable = "EPIC_HOSTED_URL";

    internal const string ClientIdVariable = "EPIC_HOSTED_CLIENT_ID";

    /// <summary>
    /// Reads the settings of connected mode.
    /// </summary>
    /// <param name="readEnvironmentVariable">Reads a setting by name.</param>
    /// <returns>The validated settings, or <see langword="null"/> when no host is configured: standalone mode.</returns>
    /// <exception cref="ModuleException">
    /// A host is configured with an address or a client ID that cannot be used. Local Epic then does not start: falling
    /// back to standalone mode would store documents where the person did not ask for.
    /// </exception>
    internal static HostSettings? Read(Func<string, string?> readEnvironmentVariable)
    {
        string? configured = readEnvironmentVariable(AddressVariable)?.Trim();
        if (string.IsNullOrEmpty(configured))
        {
            return null;
        }

        // The message names the problem and not the value: an address can carry user information.
        if (!HostAddress.TryCreate(configured, out HostAddress? address, out string? problem))
        {
            throw new ModuleException("MOD003",
                $"{AddressVariable} must be the HTTPS address of a host, with a host name and at most a port: {problem}.");
        }

        string? clientId = readEnvironmentVariable(ClientIdVariable)?.Trim();
        if (string.IsNullOrEmpty(clientId))
        {
            throw new ModuleException("MOD003", $"{AddressVariable} requires {ClientIdVariable}, the client ID that the operator of the host issued.");
        }

        // The client ID is shown to a person inside a command line to copy, so it holds nothing that a shell reads
        // as more than one word.
        return clientId.Length <= 200 && clientId.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~' or ':' or '/' or '@')
            ? new(address, clientId, HostedCommand.SignInLine(address, clientId))
            : throw new ModuleException("MOD003",
                $"{ClientIdVariable} can hold letters, digits and the characters - . _ ~ : / @, and at most 200 of them.");
    }
}
