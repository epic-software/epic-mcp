using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Mcp.Hosting;
using Epic.Modules.Index;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Mcp.Host.Hosted;

/// <summary>
/// The two commands that a person runs in a terminal for connected mode: sign in to the host, and sign out of it.
/// </summary>
/// <remarks>
/// They are commands of this program and not tools, because a sign-in needs a person and a browser. The process that
/// an MCP client starts has neither, and a model must not be able to start a sign-in. A command serves no MCP client:
/// it does its work, prints the outcome and ends.
/// </remarks>
internal static class HostedCommand
{
    internal const string SignIn = "sign-in";
    internal const string SignOut = "sign-out";
    private const string HostOption = "--host";
    private const string ClientIdOption = "--client-id";
    private const string Usage = $"Epic.Mcp.Host {SignIn}|{SignOut} [{HostOption} <https address>] [{ClientIdOption} <client ID>]";

    /// <summary>
    /// Tells whether the arguments of the program name one of the commands.
    /// </summary>
    internal static bool Matches(IReadOnlyList<string> arguments) => arguments is [SignIn or SignOut, ..];

    /// <summary>
    /// Gives the command line that signs in to a host, for a person to copy.
    /// </summary>
    internal static string SignInLine(HostAddress address, string clientId) =>
        $"Epic.Mcp.Host {SignIn} {HostOption} {address} {ClientIdOption} {clientId}";

    /// <summary>
    /// Runs a command.
    /// </summary>
    /// <param name="arguments">The arguments of the program, starting with the command.</param>
    /// <param name="readEnvironmentVariable">Reads a setting that the arguments do not give.</param>
    /// <param name="output">Receives what the person is told.</param>
    /// <param name="errors">Receives why the command failed.</param>
    /// <param name="openBrowser">Opens the sign-in page in the person's browser.</param>
    /// <param name="configure">Replaces services, in a test.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    /// <returns>The exit code: 0 when the command did its work, 1 when it did not.</returns>
    internal static async Task<int> RunAsync(IReadOnlyList<string> arguments, Func<string, string?> readEnvironmentVariable, TextWriter output,
        TextWriter errors, Action<Uri> openBrowser, Action<IServiceCollection>? configure, CancellationToken cancellationToken)
    {
        try
        {
            HostSettings settings = Settings(arguments, readEnvironmentVariable);
            var services = new ServiceCollection();
            configure?.Invoke(services);
            services.AddHostConnection(settings);
            ServiceProvider provider = services.BuildServiceProvider();
            await using (provider.ConfigureAwait(false))
            {
                HostSignIn signIn = provider.GetRequiredService<HostSignIn>();
                if (arguments[0] == SignOut)
                {
                    signIn.SignOut();
                    await output.WriteLineAsync($"Signed out of {settings.Address}. The sign-in is removed from this PC.").ConfigureAwait(false);
                    return 0;
                }

                await output.WriteLineAsync($"Signing in to {settings.Address}.").ConfigureAwait(false);
                await signIn.SignInAsync(IndexModule.HostSignInPath, page =>
                {
                    output.WriteLine("Your browser opens the sign-in page. If it does not, open this address yourself:");
                    output.WriteLine(page.AbsoluteUri);
                    openBrowser(page);
                }, HostSignIn.DefaultWait, cancellationToken).ConfigureAwait(false);
                await output.WriteLineAsync("Signed in. Local Epic uses this sign-in from now on. It is kept for your account on this PC only.")
                    .ConfigureAwait(false);
                return 0;
            }
        }
        catch (Exception failure) when (failure is ModuleException or HostSignInException or HostUnavailableException)
        {
            await errors.WriteLineAsync(failure.Message).ConfigureAwait(false);
            return 1;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await errors.WriteLineAsync("Stopped. Nothing was stored.").ConfigureAwait(false);
            return 1;
        }
    }

    // An option of the command line wins over the setting of the same meaning. A person runs the command in a
    // terminal, where the settings of the MCP client's configuration are usually not present.
    private static HostSettings Settings(IReadOnlyList<string> arguments, Func<string, string?> readEnvironmentVariable)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int index = 1; index < arguments.Count; index += 2)
        {
            if (arguments[index] is not (HostOption or ClientIdOption) || index + 1 == arguments.Count || !options.TryAdd(arguments[index], arguments[index + 1]))
            {
                throw new ModuleException("MOD003", $"Usage: {Usage}");
            }
        }

        return HostedMode.Read(name => name switch
        {
            HostedMode.AddressVariable => options.GetValueOrDefault(HostOption) ?? readEnvironmentVariable(name),
            HostedMode.ClientIdVariable => options.GetValueOrDefault(ClientIdOption) ?? readEnvironmentVariable(name),
            _ => readEnvironmentVariable(name)
        }) ?? throw new ModuleException("MOD003", $"Name the host with {HostOption} or {HostedMode.AddressVariable}. Usage: {Usage}");
    }
}
