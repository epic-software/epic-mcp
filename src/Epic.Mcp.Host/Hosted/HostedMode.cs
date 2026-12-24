using Epic.Infra.Hosted.Addressing;
using Epic.Mcp.Hosting;
using Epic.Modules.Backlog;
using Epic.Modules.Index;
using Epic.Modules.Reviews;
using Epic.Workspace.Contracts;

namespace Epic.Mcp.Host.Hosted;

/// <summary>
/// Reads, once at start, whether this installation is connected to a host.
/// </summary>
internal static class HostedMode
{
    internal const string AddressVariable = "EPIC_HOSTED_URL";

    internal const string ClientIdVariable = "EPIC_HOSTED_CLIENT_ID";

    /// <summary>
    /// The setting that lets this PC send the text of source files to one host. Its value is the address of that host, so
    /// that it does not carry over to another host when <see cref="AddressVariable"/> changes.
    /// </summary>
    internal const string SourceTextVariable = "EPIC_HOSTED_SOURCE_TEXT";

    /// <summary>
    /// Reads the settings of connected mode for the server that an MCP client starts.
    /// </summary>
    /// <param name="readEnvironmentVariable">Reads a setting by name.</param>
    /// <param name="program">The running program, with which the command line that signs in starts.</param>
    /// <param name="modules">The identifiers of the modules that the server composes.</param>
    /// <returns>The validated settings, or <see langword="null"/> when no host is configured: standalone mode.</returns>
    /// <exception cref="ModuleException">
    /// The settings cannot be used, as for <see cref="Read"/>, or a host is configured for a server with the Index, Backlog or Reviews
    /// module while <see cref="WorkspaceAccess.EnvironmentVariable"/> is set, also to an empty value. That limit names
    /// local workspaces, and the host serves its own, so it cannot narrow what the host serves. Local Epic then
    /// does not start rather than serve more than the operator allowed.
    /// </exception>
    /// <remarks>
    /// A server without any connected module starts with the limit. The commands that sign in
    /// and out read the settings with <see cref="Read"/>, which ignores the limit: a terminal can hold settings that
    /// belong to something else.
    /// </remarks>
    internal static HostSettings? ReadForServer(Func<string, string?> readEnvironmentVariable, RunningProgram program,
        IReadOnlyCollection<string> modules)
    {
        HostSettings? settings = Read(readEnvironmentVariable, program);
        return settings is not null && (modules.Contains(IndexModule.ModuleId) || modules.Contains(BacklogModule.ModuleId) || modules.Contains(ReviewsModule.ModuleId))
            && readEnvironmentVariable(WorkspaceAccess.EnvironmentVariable) is not null
            ? throw new ModuleException("MOD003",
                $"Local Epic does not start in connected mode while {WorkspaceAccess.EnvironmentVariable} is set, even to an empty value: the limit "
                + $"names local workspaces and cannot narrow what the host serves. Remove {WorkspaceAccess.EnvironmentVariable}, or remove "
                + $"{AddressVariable} to run standalone.")
            : settings;
    }

    /// <summary>
    /// Reads the settings of connected mode.
    /// </summary>
    /// <param name="readEnvironmentVariable">Reads a setting by name.</param>
    /// <param name="program">The running program, with which the command line that signs in starts.</param>
    /// <returns>The validated settings, or <see langword="null"/> when no host is configured: standalone mode.</returns>
    /// <exception cref="ModuleException">
    /// A host is configured with an address or a client ID that cannot be used. Local Epic then does not start: falling
    /// back to standalone mode would store documents where the person did not ask for.
    /// </exception>
    internal static HostSettings? Read(Func<string, string?> readEnvironmentVariable, RunningProgram program)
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

        // The client ID is shown to a person inside a command line to copy, so it holds nothing that ends a word in a
        // shell or that a shell reads inside double quotes. HostedCommand.SignInLine quotes what a shell reads at the
        // start of a word.
        return clientId.Length <= 200 && clientId.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~' or ':' or '/' or '@')
            ? new(address, clientId, HostedCommand.SignInLine(program, address, clientId), program.Shell)
            {
                SourceTextAllowed = HostAddress.TryCreate(readEnvironmentVariable(SourceTextVariable)?.Trim() ?? "", out HostAddress? allowed, out _)
                    && allowed.Origin == address.Origin,
                SourceTextInstruction = $"To allow it, the person sets {SourceTextVariable} to {address} in the environment of this Epic server in the "
                    + "configuration of the MCP client, next to " + AddressVariable + ", and starts the client again."
            }
            : throw new ModuleException("MOD003",
                $"{ClientIdVariable} can hold letters, digits and the characters - . _ ~ : / @, and at most 200 of them.");
    }
}
