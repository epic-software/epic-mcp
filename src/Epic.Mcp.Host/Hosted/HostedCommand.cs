using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Mcp.Hosting;
using Epic.Modules.Index.Composition;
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
    /// Gives the command line that signs in to a host, for a person to copy. It starts with the program that runs, so
    /// it runs where the program is installed, which is not on the PATH.
    /// </summary>
    /// <param name="program">The running program.</param>
    /// <param name="address">The host to sign in to.</param>
    /// <param name="clientId">The client ID that the operator of the host issued, as <see cref="HostedMode.Read"/> admits it.</param>
    /// <returns>The command line, in the form that <see cref="RunningProgram.Shell"/> names.</returns>
    internal static string SignInLine(RunningProgram program, HostAddress address, string clientId) =>
        $"{program.Typed} {SignIn} {HostOption} {address} {ClientIdOption} {Typed(clientId)}";

    // No character of an admitted client ID ends a word, but a shell reads three of them at the start of one.
    // PowerShell takes @ for a variable to spread out and hands over nothing, and it splits a word that starts with -
    // at its first . or :. PowerShell and a POSIX shell put the home folder in place of ~. So only a client ID that
    // starts with a letter or a digit is written as it is, and any other in double quotes. Inside them PowerShell reads
    // $ and the backtick, cmd reads %, and a POSIX shell reads $, the backtick and the backslash. A client ID holds
    // none of these, so the quoted word runs in every shell that the line is written for.
    private static string Typed(string clientId) =>
        clientId.Length != 0 && char.IsAsciiLetterOrDigit(clientId[0]) ? clientId : $"\"{clientId}\"";

    /// <summary>
    /// Runs a command.
    /// </summary>
    /// <param name="arguments">The arguments of the program, starting with the command.</param>
    /// <param name="program">The running program, with which the command line that signs in starts.</param>
    /// <param name="readEnvironmentVariable">Reads a setting that the arguments do not give.</param>
    /// <param name="output">Receives what the person is told.</param>
    /// <param name="errors">Receives why the command failed.</param>
    /// <param name="openBrowser">Opens the sign-in page in the person's browser.</param>
    /// <param name="configure">Replaces services, in a test.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    /// <returns>The exit code: 0 when the command did its work, 1 when it did not.</returns>
    internal static async Task<int> RunAsync(IReadOnlyList<string> arguments, RunningProgram program, Func<string, string?> readEnvironmentVariable,
        TextWriter output, TextWriter errors, Action<Uri> openBrowser, Action<IServiceCollection>? configure, CancellationToken cancellationToken)
    {
        try
        {
            HostSettings settings = Settings(arguments, readEnvironmentVariable, program);
            var services = new ServiceCollection();
            configure?.Invoke(services);
            services.AddHostConnection(settings);
            ServiceProvider provider = services.BuildServiceProvider();
            await using (provider.ConfigureAwait(false))
            {
                HostSignIn signIn = provider.GetRequiredService<HostSignIn>();
                if (arguments[0] == SignOut)
                {
                    await signIn.SignOutAsync(cancellationToken).ConfigureAwait(false);
                    await output.WriteLineAsync($"Signed out of {settings.Address}. The sign-in is removed from this PC.").ConfigureAwait(false);
                    return 0;
                }

                await output.WriteLineAsync($"Signing in to {settings.Address}.").ConfigureAwait(false);
                await signIn.SignInAsync(LocalIndexModule.HostSignInPath, page =>
                {
                    // The person must be able to open the page, so its whole address is printed. It holds the state and
                    // the hash of the proof key of this sign-in. The code and the proof key itself are never in it.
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
            // Every failure is written without the cancellation token, which may be what ended the command.
            await errors.WriteLineAsync(failure.Message.AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return 1;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException
            or System.Security.Cryptography.CryptographicException or System.Net.Sockets.SocketException)
        {
            // This PC failed the command rather than the host: a file, the protection of the sign-in, or the loopback
            // port that the browser comes back to.
            await errors.WriteLineAsync($"The command failed on this PC: {failure.Message.ReplaceLineEndings(" ")}".AsMemory(),
                CancellationToken.None).ConfigureAwait(false);
            return 1;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A stop ends only a wait. Once a write or a removal of the sign-in started, it is not stopped, so a stop
            // leaves the kept sign-in as it was.
            string stopped = arguments[0] == SignOut ? "Stopped. The sign-in was not removed." : "Stopped. Nothing was stored.";
            await errors.WriteLineAsync(stopped.AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return 1;
        }
    }

    // An option of the command line wins over the setting of the same meaning. A person runs the command in a
    // terminal, where the settings of the MCP client's configuration are usually not present.
    private static HostSettings Settings(IReadOnlyList<string> arguments, Func<string, string?> readEnvironmentVariable, RunningProgram program)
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
        }, program) ?? throw new ModuleException("MOD003", $"Name the host with {HostOption} or {HostedMode.AddressVariable}. Usage: {Usage}");
    }
}
