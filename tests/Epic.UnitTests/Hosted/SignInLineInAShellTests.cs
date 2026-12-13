using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Mcp.Host.Hosted;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Hands the command line that a person is told to run to the shells that the message names, and checks the words that
/// arrive in the program.
/// </summary>
/// <remarks>
/// The program is a <see cref="StandInProgram"/>, so nothing signs in. PowerShell 7 runs the lines on every operating
/// system, as it runs the build of this repository. Windows PowerShell and cmd run them on Windows, and a POSIX shell
/// elsewhere.
/// </remarks>
public sealed class SignInLineInAShellTests : IDisposable
{
    private const string InstallFolder = @"C:\Users\person\AppData\Local\EpicMcp\current\";
    private const string InstalledProgram = InstallFolder + "Epic.Mcp.Host.exe";
    private const string OnWindowsOnly = "Windows PowerShell and cmd are shells of Windows.";
    private const string NotOnWindows = "A POSIX shell on Windows reads the backslashes of a Windows path and is not served.";

    // The usual forms first, then every character that a client ID can start with besides a letter and a digit.
    private static readonly string[] s_clientIds =
    [
        "client-1", "0f8fad5b-d9cb-469f-a165-70867728950e", "api://epic/local", "epic.local_1~x@tenant", "007",
        "@tenant", "~/id", "~", "-a.b", "-a:b", "_x", ".x", ":x", "/x"
    ];

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("epic-sign-in-line-");

    /// <summary>
    /// Removes the folder of the test.
    /// </summary>
    public void Dispose() => _directory.Delete(recursive: true);

    /// <summary>
    /// Gives what a server that <paramref name="program"/> runs tells a person to type to sign in as a client.
    /// </summary>
    private static HostSettings Sut(RunningProgram program, string clientId) => HostedMode.Read(name => name switch
    {
        "EPIC_HOSTED_URL" => "https://epic.test",
        "EPIC_HOSTED_CLIENT_ID" => clientId,
        _ => null
    }, program)!;

    /// <summary>
    /// A client ID that starts with a letter or a digit is printed as it is, which keeps the usual line free of quotes.
    /// Any other start is printed in double quotes.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("client-1", "client-1")]
    [Arguments("0f8fad5b-d9cb-469f-a165-70867728950e", "0f8fad5b-d9cb-469f-a165-70867728950e")]
    [Arguments("api://epic/local", "api://epic/local")]
    [Arguments("epic.local_1~x@tenant", "epic.local_1~x@tenant")]
    [Arguments("@tenant", "\"@tenant\"")]
    [Arguments("~/id", "\"~/id\"")]
    [Arguments("-a.b", "\"-a.b\"")]
    [Arguments("_x", "\"_x\"")]
    public async Task SignInCommand_ClientId_IsPrintedInDoubleQuotesUnlessItStartsWithALetterOrADigit(string clientId, string printed)
    {
        // Arrange
        var program = RunningProgram.Of(InstalledProgram, InstallFolder);

        // Act
        HostSettings settings = Sut(program, clientId);

        // Assert
        await Assert.That((settings.SignInCommand, settings.SignInShell))
            .IsEqualTo(($"{InstalledProgram} sign-in --host https://epic.test --client-id {printed}", null));
    }

    /// <summary>
    /// A line that names no shell runs as printed in every terminal. A client ID can start with a character that a
    /// shell reads at the start of a word: PowerShell passes nothing for <c>@tenant</c> and splits <c>-a.b</c>, and
    /// PowerShell and a POSIX shell put the home folder in place of <c>~</c>.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    [Arguments("cmd")]
    [Arguments("sh")]
    public async Task SignInCommand_ForAnyTerminal_BringsEveryAdmittedClientIdToTheProgramAsOneWord(string shell, CancellationToken cancellationToken)
    {
        // Arrange
        Skip.When(shell is "powershell" or "cmd" && !OperatingSystem.IsWindows(), OnWindowsOnly);
        Skip.When(shell is "sh" && OperatingSystem.IsWindows(), NotOnWindows);
        (string ClientId, StandInProgram Program, HostSettings Settings)[] cases =
            [.. s_clientIds.Select((clientId, number) => Case($"plain-{number}", clientId))];

        // Act
        string errors = await StandInProgram.TypeAsync(shell, _directory.FullName, [.. cases.Select(item => item.Settings.SignInCommand)], cancellationToken);

        // Assert
        await Assert.That(cases.All(item => item.Settings.SignInShell is null)).IsTrue();
        await Assert.That(cases.Select(item => $"{item.ClientId}: {item.Program.Words()}"))
            .IsEquivalentTo(s_clientIds.Select(clientId => $"{clientId}: sign-in | --host | https://epic.test | --client-id | {clientId}"),
                CollectionOrdering.Matching).Because(errors);
    }

    /// <summary>
    /// A program in a folder whose name holds a space and a single quote is written for PowerShell, in single quotes
    /// with the quote doubled. The client ID arrives there as it does in a line for any terminal.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task SignInCommand_ForPowerShell_BringsEveryAdmittedClientIdToTheProgramAsOneWord(string shell, CancellationToken cancellationToken)
    {
        // Arrange
        Skip.When(shell is "powershell" && !OperatingSystem.IsWindows(), OnWindowsOnly);
        (string ClientId, StandInProgram Program, HostSettings Settings)[] cases =
            [.. s_clientIds.Select((clientId, number) => Case($"it's number {number}", clientId))];

        // Act
        string errors = await StandInProgram.TypeAsync(shell, _directory.FullName, [.. cases.Select(item => item.Settings.SignInCommand)], cancellationToken);

        // Assert
        await Assert.That(cases.All(item => item.Settings.SignInShell == "PowerShell")).IsTrue();
        await Assert.That(cases[0].Settings.SignInCommand).StartsWith($"dotnet 'it''s number 0{Path.DirectorySeparatorChar}Epic.Mcp.Host.dll' sign-in ");
        await Assert.That(cases.Select(item => $"{item.ClientId}: {item.Program.Words()}"))
            .IsEquivalentTo(s_clientIds.Select(clientId => $"{clientId}: sign-in | --host | https://epic.test | --client-id | {clientId}"),
                CollectionOrdering.Matching).Because(errors);
    }

    /// <summary>
    /// The words that PowerShell hands over are the arguments of the sign-in command. With them the command asks the
    /// sign-in page for the client that the settings name, and not for another one or for none.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("@tenant")]
    [Arguments("~/id")]
    public async Task RunAsync_TheWordsThatPowerShellHandsOver_AskTheSignInPageForTheClientOfTheSettings(string clientId, CancellationToken cancellationToken)
    {
        // Arrange
        (_, StandInProgram program, HostSettings settings) = Case("plain", clientId);
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore();
        string errors = await StandInProgram.TypeAsync("pwsh", _directory.FullName, [settings.SignInCommand], cancellationToken);
        string[] words = program.Words().Split(" | ");

        // Act
        await HostedCommand.RunAsync(words, program.Typed, _ => null, TextWriter.Null, TextWriter.Null, server.Browser(), services =>
        {
            services.AddSingleton(new HostTransport(server, TimeSpan.FromSeconds(30)));
            services.AddSingleton<IHostTokenStore>(store);
        }, cancellationToken);

        // Assert
        await Assert.That(server.Authorization?.GetValueOrDefault("client_id")).IsEqualTo(clientId).Because(errors);
    }

    private (string ClientId, StandInProgram Program, HostSettings Settings) Case(string folderName, string clientId)
    {
        var program = new StandInProgram(_directory.FullName, folderName);
        return (clientId, program, Sut(program.Typed, clientId));
    }
}
