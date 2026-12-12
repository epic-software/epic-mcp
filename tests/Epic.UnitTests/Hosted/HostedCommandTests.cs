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
    private static readonly string[] s_signIn = ["sign-in", "--host", "https://epic.test", "--client-id", "client-one"];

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
        int exitCode = await HostedCommand.RunAsync(s_signIn, _ => null, output, errors, server.Browser(), Replace(server, store), cancellationToken);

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
        int exitCode = await HostedCommand.RunAsync(["sign-out", .. s_signIn[1..]], _ => null, output, errors, _ => { }, Replace(server, store),
            cancellationToken);

        // Assert
        await Assert.That((exitCode, store.Tokens is null, server.Requests.Count)).IsEqualTo((0, true, 0));
        await Assert.That($"{output}").Contains("Signed out of https://epic.test.");
    }

    /// <summary>
    /// A person is told to run the command that the settings carry. That exact line has to work.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task RunAsync_TheCommandThatASignInRequiredMessageNames_SignsInToThatHost(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore();
        using var output = new StringWriter();
        string[] typed = ConnectedIndex.Settings.SignInCommand.Split(' ');

        // Act
        int exitCode = await HostedCommand.RunAsync(typed[1..], _ => null, output, TextWriter.Null, server.Browser(), Replace(server, store),
            cancellationToken);

        // Assert
        await Assert.That((typed[0], HostedCommand.Matches(typed[1..]), exitCode, store.Tokens?.Host, store.Tokens?.ClientId))
            .IsEqualTo(("Epic.Mcp.Host", true, 0, "https://epic.test", "client-one"));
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
        int exitCode = await HostedCommand.RunAsync(["sign-in"], settings, TextWriter.Null, TextWriter.Null, server.Browser(), Replace(server, store),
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
        int exitCode = await HostedCommand.RunAsync(line.Split(' '), _ => null, TextWriter.Null, errors, _ => { }, Replace(server, store),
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
        int exitCode = await HostedCommand.RunAsync(s_signIn, _ => null, TextWriter.Null, errors, _ => opened++, Replace(server, store),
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

    private static Action<IServiceCollection> Replace(TestAuthorizationServer server, IHostTokenStore store) => services =>
    {
        services.AddSingleton(new HostTransport(server, TimeSpan.FromSeconds(30)));
        services.AddSingleton(store);
    };
}
