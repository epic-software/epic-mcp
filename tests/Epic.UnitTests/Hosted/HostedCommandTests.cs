using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Mcp.Host.Hosted;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Runs the two commands of connected mode as a person does in a terminal, against a test host and a test
/// authorization server.
/// </summary>
public sealed class HostedCommandTests
{
    private const string InstallFolder = @"C:\Users\person\AppData\Local\EpicMcp\current\";
    private const string InstalledProgram = InstallFolder + "Epic.Mcp.Host.exe";
    private static readonly string[] s_signIn = ["sign-in", "--host", "https://epic.test", "--client-id", "client-one"];
    private static readonly RunningProgram s_program = RunningProgram.Of(InstalledProgram, InstallFolder);

    [Test]
    [EpicRequirement("REQ-C10")]
    public async Task RunAsync_SignIn_KeepsTheSignInAndTellsThePersonWhereToSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore();
        using var output = new StringWriter();
        using var errors = new StringWriter();

        // Act
        int exitCode = await HostedCommand.RunAsync(s_signIn, s_program, _ => null, output, errors, server.Browser(), Replace(server, store),
            cancellationToken);

        // Assert
        await Assert.That((exitCode, store.Tokens?.AccessToken, $"{errors}")).IsEqualTo((0, TestAuthorizationServer.AccessToken, ""));
        await Assert.That($"{output}").Contains("Signing in to https://epic.test.").And.Contains("https://login.test/tenant-one/oauth2/authorize?")
            .And.Contains("Signed in.").And.DoesNotContain(TestAuthorizationServer.AccessToken).And.DoesNotContain(TestAuthorizationServer.RefreshToken);
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task RunAsync_SignOut_RemovesTheSignInWithoutARequest(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(null) };
        using var output = new StringWriter();
        using var errors = new StringWriter();

        // Act
        int exitCode = await HostedCommand.RunAsync(["sign-out", .. s_signIn[1..]], s_program, _ => null, output, errors, _ => { }, Replace(server, store),
            cancellationToken);

        // Assert
        await Assert.That((exitCode, store.Tokens is null, server.Requests.Count)).IsEqualTo((0, true, 0));
        await Assert.That($"{output}").Contains("Signed out of https://epic.test.");
    }

    /// <summary>
    /// A person is told to run the command that the settings of the server carry. That exact line has to work: its first
    /// word is the full path of the installed program, which is not on the PATH, and the program signs in to that host
    /// with the words that follow, as a shell hands them over.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task RunAsync_TheCommandThatASignInRequiredMessageNames_SignsInToThatHost(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore();
        using var output = new StringWriter();
        HostSettings settings = HostedMode.ReadForServer(ConnectedSettings, s_program, ["index", "workspace"])!;
        string[] typed = settings.SignInCommand.Split(' ');

        // Act
        int exitCode = await HostedCommand.RunAsync(typed[1..], s_program, _ => null, output, TextWriter.Null, server.Browser(), Replace(server, store),
            cancellationToken);

        // Assert
        await Assert.That((typed[0], HostedCommand.Matches(typed[1..]), exitCode, store.Tokens?.Host, store.Tokens?.ClientId))
            .IsEqualTo((InstalledProgram, true, 0, "https://epic.test", "client-one"));
    }

    /// <summary>
    /// The line starts with the program that runs. Where its path holds no white space and no character that a shell
    /// reads, PowerShell and cmd run it as printed, and so does a POSIX shell on Linux. Run by the .NET host, the program
    /// is the file that the host runs.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(InstalledProgram, InstallFolder,
        @"C:\Users\person\AppData\Local\EpicMcp\current\Epic.Mcp.Host.exe sign-in --host https://epic.test --client-id client-one")]
    [Arguments("/home/person/.local/share/epic-mcp/current/Epic.Mcp.Host", "/home/person/.local/share/epic-mcp/current/",
        "/home/person/.local/share/epic-mcp/current/Epic.Mcp.Host sign-in --host https://epic.test --client-id client-one")]
    [Arguments("C:/Program Files/dotnet/dotnet.exe", "C:/source/epic-mcp/src/Epic.Mcp.Host/bin/Debug/net11.0/",
        "dotnet C:/source/epic-mcp/src/Epic.Mcp.Host/bin/Debug/net11.0/Epic.Mcp.Host.dll sign-in --host https://epic.test --client-id client-one")]
    [Arguments(null, "/opt/epic/", "dotnet /opt/epic/Epic.Mcp.Host.dll sign-in --host https://epic.test --client-id client-one")]
    public async Task SignInLine_ProgramThatEveryShellRunsAsPrinted_StartsWithThatProgram(string? processPath, string baseDirectory, string expected)
    {
        // Arrange
        var program = RunningProgram.Of(processPath, baseDirectory);

        // Act
        string line = HostedCommand.SignInLine(program, ConnectedIndex.Settings.Address, "client-one");

        // Assert
        await Assert.That((line, program.Shell)).IsEqualTo((expected, null));
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(@"/opt/epic\dev/Epic.Mcp.Host", @"'/opt/epic\dev/Epic.Mcp.Host'")]
    [Arguments("/opt/epic*[test]?/Epic.Mcp.Host", "'/opt/epic*[test]?/Epic.Mcp.Host'")]
    [Arguments("/opt/epic[development]/Epic.Mcp.Host", "'/opt/epic[development]/Epic.Mcp.Host'")]
    public async Task SignInLine_PosixPathsWithLiteralShellCharacters_AreQuotedAsOnePath(string path, string expected)
    {
        var program = RunningProgram.Of(path, "/opt");
        string line = HostedCommand.SignInLine(program, ConnectedIndex.Settings.Address, "client-one");

        await Assert.That((line, program.Shell))
            .IsEqualTo(($"{expected} sign-in --host https://epic.test --client-id client-one", "a POSIX shell"));
    }

    /// <summary>
    /// A quoted path at the start of a line runs in cmd and not in PowerShell, and the call operator of PowerShell fails
    /// in cmd. A path with white space or a character that a shell reads is therefore written for PowerShell, in single
    /// quotes in which each single quote is doubled.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(@"C:\Users\A Person\AppData\Local\EpicMcp\current\Epic.Mcp.Host.exe",
        @"& 'C:\Users\A Person\AppData\Local\EpicMcp\current\Epic.Mcp.Host.exe' sign-in --host https://epic.test --client-id client-one")]
    [Arguments(@"C:\Users\Pat O'Hara\AppData\Local\EpicMcp\current\Epic.Mcp.Host.exe",
        @"& 'C:\Users\Pat O''Hara\AppData\Local\EpicMcp\current\Epic.Mcp.Host.exe' sign-in --host https://epic.test --client-id client-one")]
    [Arguments(@"C:\Users\R&D\AppData\Local\EpicMcp\current\Epic.Mcp.Host.exe",
        @"& 'C:\Users\R&D\AppData\Local\EpicMcp\current\Epic.Mcp.Host.exe' sign-in --host https://epic.test --client-id client-one")]
    [Arguments(@"C:\Tools\Epic=Mcp\Epic.Mcp.Host.exe",
        @"& 'C:\Tools\Epic=Mcp\Epic.Mcp.Host.exe' sign-in --host https://epic.test --client-id client-one")]
    [Arguments("C:\\Users\\O\u2019Hara\\AppData\\Local\\EpicMcp\\current\\Epic.Mcp.Host.exe",
        "& 'C:\\Users\\O\u2019\u2019Hara\\AppData\\Local\\EpicMcp\\current\\Epic.Mcp.Host.exe' sign-in --host https://epic.test --client-id client-one")]
    public async Task SignInLine_ProgramThatNotEveryShellRunsAsPrinted_IsWrittenForPowerShell(string processPath, string expected)
    {
        // Arrange
        var program = RunningProgram.Of(processPath, InstallFolder);

        // Act
        string line = HostedCommand.SignInLine(program, ConnectedIndex.Settings.Address, "client-one");

        // Assert
        await Assert.That((line, program.Shell)).IsEqualTo((expected, "PowerShell"));
    }

    /// <summary>
    /// Inside double quotes PowerShell still reads <c>$</c> and the backtick, and cmd reads <c>%</c>, so the file that
    /// the .NET host runs is written for PowerShell too when its path holds white space or a character that a shell reads.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("/home/person/Epic Sources/bin/",
        "dotnet '/home/person/Epic Sources/bin/Epic.Mcp.Host.dll' sign-in --host https://epic.test --client-id client-one")]
    [Arguments(@"C:/src/$work/bin/", @"dotnet 'C:/src/$work/bin/Epic.Mcp.Host.dll' sign-in --host https://epic.test --client-id client-one")]
    [Arguments(@"C:/src/100%PATH%/bin/", @"dotnet 'C:/src/100%PATH%/bin/Epic.Mcp.Host.dll' sign-in --host https://epic.test --client-id client-one")]
    [Arguments("C:/src/it’s/bin/", "dotnet 'C:/src/it’’s/bin/Epic.Mcp.Host.dll' sign-in --host https://epic.test --client-id client-one")]
    public async Task SignInLine_DevelopmentBuildWhosePathAShellReads_IsWrittenForPowerShell(string baseDirectory, string expected)
    {
        // Arrange
        var program = RunningProgram.Of("C:/Program Files/dotnet/dotnet.exe", baseDirectory);

        // Act
        string line = HostedCommand.SignInLine(program, ConnectedIndex.Settings.Address, "client-one");

        // Assert
        await Assert.That((line, program.Shell)).IsEqualTo((expected, "PowerShell"));
    }

    /// <summary>
    /// A terminal can hold settings that belong to something else. The workspace limit stops the server that an MCP
    /// client starts in connected mode, and not the commands.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C24")]
    public async Task RunAsync_SignInWhileTheWorkspaceLimitIsSet_SignsIn(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore();
        Func<string, string?> settings = name => name == "MCP_ALLOWED_WORKSPACES" ? "" : null;

        // Act
        int exitCode = await HostedCommand.RunAsync(s_signIn, s_program, settings, TextWriter.Null, TextWriter.Null, server.Browser(), Replace(server, store),
            cancellationToken);

        // Assert
        await Assert.That((exitCode, store.Tokens?.Host)).IsEqualTo((0, "https://epic.test"));
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    public async Task RunAsync_NoOptions_TakesTheHostAndTheClientIdFromTheSettings(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore();
        Func<string, string?> settings = name => name switch
        {
            "EPIC_HOSTED_URL" => "https://epic.test",
            "EPIC_HOSTED_CLIENT_ID" => "client-one",
            _ => null
        };

        // Act
        int exitCode = await HostedCommand.RunAsync(["sign-in"], s_program, settings, TextWriter.Null, TextWriter.Null, server.Browser(), Replace(server, store),
            cancellationToken);

        // Assert
        await Assert.That((exitCode, store.Tokens?.Host)).IsEqualTo((0, "https://epic.test"));
    }

    [Test]
    [EpicRequirement("REQ-C07")]
    [Arguments("sign-in", "Name the host")]
    [Arguments("sign-in --host", "Usage:")]
    [Arguments("sign-in --port 443", "Usage:")]
    [Arguments("sign-in --host https://epic.test --host https://other.test", "Usage:")]
    [Arguments("sign-in --host http://epic.test --client-id client-one", "it does not use HTTPS")]
    [Arguments("sign-in --host https://epic.test", "EPIC_HOSTED_CLIENT_ID")]
    [Arguments("sign-out", "Name the host")]
    public async Task RunAsync_ArgumentsThatNameNoUsableHost_FailWithTheReasonAndSendNothing(string line, string reason,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore();
        using var errors = new StringWriter();

        // Act
        int exitCode = await HostedCommand.RunAsync(line.Split(' '), s_program, _ => null, TextWriter.Null, errors, _ => { }, Replace(server, store),
            cancellationToken);

        // Assert
        await Assert.That((exitCode, server.Requests.Count, store.Tokens)).IsEqualTo((1, 0, null));
        await Assert.That($"{errors}").Contains(reason);
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    public async Task RunAsync_HostThatDoesNotSayHowToSignIn_FailsWithTheReasonAndOpensNoBrowser(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { MetadataChallenge = null };
        var store = new MemoryHostTokenStore();
        using var errors = new StringWriter();
        int opened = 0;

        // Act
        int exitCode = await HostedCommand.RunAsync(s_signIn, s_program, _ => null, TextWriter.Null, errors, _ => opened++, Replace(server, store),
            cancellationToken);

        // Assert
        await Assert.That((exitCode, opened, store.Tokens)).IsEqualTo((1, 0, null));
        await Assert.That($"{errors}").Contains("did not say how to sign in");
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    [Arguments("sign-in", true)]
    [Arguments("sign-out", true)]
    [Arguments("--urls", false)]
    [Arguments("signin", false)]
    public async Task Matches_FirstArgument_DecidesWhetherTheProgramRunsACommandOrServesAClient(string first, bool expected)
    {
        // Act
        bool isCommand = HostedCommand.Matches([first, "--host", "https://epic.test"]);

        // Assert
        await Assert.That((isCommand, HostedCommand.Matches([]))).IsEqualTo((expected, false));
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    public async Task RunAsync_CheckIdentity_BindsBothRequestsAndPrintsOnlyTheVerifiedAccount(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { Resource = "https://epic.test/api", Scopes = ["platform.read"] };
        using var store = new MemoryHostTokenStore();
        using var output = new StringWriter();
        string[] command = ["check-identity", .. s_signIn[1..], "--issuer", TestAuthorizationServer.Issuer];

        // Act
        int exitCode = await HostedCommand.RunAsync(command, s_program, _ => null, output, TextWriter.Null, server.Browser(),
            Replace(server, store), cancellationToken);

        // Assert
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(server.Authorization!["resource"]).IsEqualTo("https://epic.test/api");
        await Assert.That(server.Authorization!["scope"]).IsEqualTo("platform.read");
        await Assert.That(server.Requests.Single(request => request.Method == "POST").Form["resource"]).IsEqualTo("https://epic.test/api");
        await Assert.That(output.ToString()).Contains("05cc5d26-1310-491b-88fc-3ac40b30b347")
            .And.DoesNotContain(TestAuthorizationServer.AccessToken).And.DoesNotContain(TestAuthorizationServer.RefreshToken);
        await Assert.That(store.Tokens).IsNull();
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    public async Task RunAsync_UnexpectedIdentityIssuer_StopsBeforeOpeningTheBrowser(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore();
        string[] command = ["check-identity", .. s_signIn[1..], "--issuer", "https://other.test/"];

        // Act
        int exitCode = await HostedCommand.RunAsync(command, s_program, _ => null, TextWriter.Null, TextWriter.Null,
            server.Browser(), Replace(server, store), cancellationToken);

        // Assert
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(server.Authorization).IsNull();
        await Assert.That(server.Requests.Count).IsEqualTo(2);
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    [Arguments(200)]
    [Arguments(503)]
    public async Task RunAsync_EpicSignOut_ClearsBeforeRemoteRevocation(int status, CancellationToken cancellationToken)
    {
        using var server = new TestAuthorizationServer();
        var address = new Uri(TestAuthorizationServer.TokenAddress, "revoke");
        using var store = new MemoryHostTokenStore
        {
            Tokens = TestAuthorizationServer.Issued(null) with { RevocationEndpoint = address }
        };
        bool removed = false;
        server.Instead[address.AbsoluteUri] = () =>
        {
            removed = store.Tokens is null;
            return new HttpResponseMessage((System.Net.HttpStatusCode)status);
        };
        using var errors = new StringWriter();

        int result = await HostedCommand.RunAsync(["sign-out", .. s_signIn[1..]], s_program, _ => null, TextWriter.Null,
            errors, _ => { }, Replace(server, store), cancellationToken);

        await Assert.That((result, removed, errors.ToString().Length == 0)).IsEqualTo((0, true, status == 200));
        await Assert.That(server.Requests.Single().Form["token_type_hint"]).IsEqualTo("refresh_token");
    }

    private static string? ConnectedSettings(string name) => name switch
    {
        "EPIC_HOSTED_URL" => "https://epic.test",
        "EPIC_HOSTED_CLIENT_ID" => "client-one",
        _ => null
    };

    private static Action<IServiceCollection> Replace(TestAuthorizationServer server, IHostTokenStore store) => services =>
    {
        services.AddSingleton(new HostTransport(server, TimeSpan.FromSeconds(30)));
        services.AddSingleton(store);
    };
}
