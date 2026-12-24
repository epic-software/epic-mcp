using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.SignIn;
using Epic.Mcp.Host.Hosted;
using Epic.Mcp.Hosting;
using Epic.Testing;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks how the settings of connected mode are read at start.
/// </summary>
public sealed class HostedModeTests
{
    private const string InstallFolder = @"C:\Users\person\AppData\Local\EpicMcp\current\";
    private const string InstalledProgram = InstallFolder + "Epic.Mcp.Host.exe";
    private const string WorkspaceLimit = "20000000-0000-0000-0000-0000000000a1";
    private static readonly RunningProgram s_program = RunningProgram.Of(InstalledProgram, InstallFolder);
    private static readonly string[] s_withIndex = ["index", "workspace"];

    [Test]
    [EpicRequirement("REQ-C03")]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public async Task Read_NoAddress_MeansStandaloneAndIgnoresTheClientId(string? address)
    {
        // Act
        HostSettings? settings = HostedMode.Read(Variables(address, "client-one"), s_program);

        // Assert
        await Assert.That(settings).IsNull();
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task Read_AddressAndClientId_GivesBothTrimmedWithTheCommandThatSignsIn()
    {
        // Act
        HostSettings? settings = HostedMode.Read(Variables(" https://epic.test ", " client-one "), s_program);

        // Assert
        await Assert.That((settings?.Address.Origin.AbsoluteUri, settings?.ClientId, settings?.SignInCommand, settings?.SignInShell))
            .IsEqualTo(("https://epic.test/", "client-one", InstalledProgram + " sign-in --host https://epic.test --client-id client-one", null));
    }

    /// <summary>
    /// The client ID is shown inside a command line that a person copies into a shell.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C07")]
    [Arguments("client one")]
    [Arguments("client-one; rm -rf ~")]
    [Arguments("client-one\"")]
    [Arguments("$(whoami)")]
    [Arguments("client-one\nsecond-line")]
    public async Task Read_ClientIdThatAShellReadsAsMoreThanOneWord_StopsTheStart(string clientId)
    {
        // Act
        Action act = () => HostedMode.Read(Variables("https://epic.test", clientId), s_program);

        // Assert
        ModuleException failure = (await Assert.That(act).ThrowsExactly<ModuleException>())!;
        await Assert.That((failure.Code, failure.Message.Contains("EPIC_HOSTED_CLIENT_ID", StringComparison.Ordinal))).IsEqualTo(("MOD003", true));
    }

    [Test]
    [EpicRequirement("REQ-C07")]
    [Arguments("0f8fad5b-d9cb-469f-a165-70867728950e")]
    [Arguments("api://epic/local")]
    [Arguments("epic.local_1~x@tenant")]
    public async Task Read_ClientIdOfTheUsualForms_IsAccepted(string clientId)
    {
        // Act
        HostSettings? settings = HostedMode.Read(Variables("https://epic.test", clientId), s_program);

        // Assert
        await Assert.That(settings?.ClientId).IsEqualTo(clientId);
    }

    [Test]
    [EpicRequirement("REQ-C07")]
    [Arguments("http://epic.test", "client-one", "it does not use HTTPS")]
    [Arguments("https://epic.test/base", "client-one", "it has more than a host name and a port")]
    [Arguments("epic.test", "client-one", "it is not an absolute address")]
    [Arguments("https://epic.test", null, "EPIC_HOSTED_CLIENT_ID")]
    [Arguments("https://epic.test", " ", "EPIC_HOSTED_CLIENT_ID")]
    public async Task Read_UnusableSettings_StopTheStartAndNameTheSetting(string address, string? clientId, string fragment)
    {
        // Act
        Action act = () => HostedMode.Read(Variables(address, clientId), s_program);

        // Assert
        ModuleException failure = (await Assert.That(act).ThrowsExactly<ModuleException>())!;
        await Assert.That(failure.Code).IsEqualTo("MOD003");
        await Assert.That(failure.Message).Contains("EPIC_HOSTED_URL").And.Contains(fragment);
    }

    [Test]
    [EpicRequirement("REQ-C07")]
    public async Task Read_RefusedAddress_IsNotRepeatedInTheMessage()
    {
        // Act
        Action act = () => HostedMode.Read(Variables("http://person:secret-value@epic.test", "client-one"), s_program);

        // Assert
        ModuleException failure = (await Assert.That(act).ThrowsExactly<ModuleException>())!;
        await Assert.That(failure.Message).DoesNotContain("secret-value");
    }

    /// <summary>
    /// The operator's workspace limit names local workspaces, and the host serves its own. An empty value, which allows
    /// no workspace, stops the start as well.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C24")]
    [Arguments("index", WorkspaceLimit)]
    [Arguments("index", "")]
    [Arguments("backlog", WorkspaceLimit)]
    [Arguments("backlog", "")]
    [Arguments("reviews", WorkspaceLimit)]
    [Arguments("reviews", "")]
    public async Task ReadForServer_ConnectedWhileTheWorkspaceLimitIsSet_StopsTheStartAndNamesBothSettings(string module, string limit)
    {
        // Act
        Action act = () => HostedMode.ReadForServer(Variables("https://epic.test", "client-one", limit), s_program, ["workspace", module]);

        // Assert
        ModuleException failure = (await Assert.That(act).ThrowsExactly<ModuleException>())!;
        await Assert.That(failure.Code).IsEqualTo("MOD003");
        await Assert.That(failure.Message).Contains("MCP_ALLOWED_WORKSPACES").And.Contains("EPIC_HOSTED_URL");
    }

    [Test]
    [EpicRequirement("REQ-C24")]
    public async Task ReadForServer_ConnectedWithoutTheWorkspaceLimit_GivesTheSettings()
    {
        // Act
        HostSettings? settings = HostedMode.ReadForServer(Variables("https://epic.test", "client-one", null), s_program, s_withIndex);

        // Assert
        await Assert.That((settings?.Address.Origin.AbsoluteUri, settings?.ClientId)).IsEqualTo(("https://epic.test/", "client-one"));
    }

    /// <summary>
    /// Workspace and Designer use only local workspaces, where the workspace limit applies.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C24")]
    [Arguments(WorkspaceLimit)]
    [Arguments("")]
    public async Task ReadForServer_ConnectedWithOnlyLocalModulesWhileTheWorkspaceLimitIsSet_GivesTheSettings(string limit)
    {
        // Act
        HostSettings? settings = HostedMode.ReadForServer(Variables("https://epic.test", "client-one", limit), s_program, ["workspace", "designer"]);

        // Assert
        await Assert.That((settings?.Address.Origin.AbsoluteUri, settings?.ClientId)).IsEqualTo(("https://epic.test/", "client-one"));
    }
    /// <summary>
    /// Standalone, the workspace limit applies to the local workspaces it names, so it does not stop the start.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C24")]
    [Arguments(null, WorkspaceLimit)]
    [Arguments(null, "")]
    [Arguments(" ", WorkspaceLimit)]
    public async Task ReadForServer_StandaloneWhileTheWorkspaceLimitIsSet_StartsStandalone(string? address, string limit)
    {
        // Act
        HostSettings? settings = HostedMode.ReadForServer(Variables(address, null, limit), s_program, s_withIndex);

        // Assert
        await Assert.That(settings).IsNull();
    }

    /// <summary>
    /// A person who is told to sign in is told the line to run, and the shell when only one shell runs it as printed.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(InstalledProgram,
        @"Run this command in a terminal on this PC, then try again: C:\Users\person\AppData\Local\EpicMcp\current\Epic.Mcp.Host.exe sign-in --host https://epic.test --client-id client-one")]
    [Arguments(@"C:\Users\A Person\AppData\Local\EpicMcp\current\Epic.Mcp.Host.exe",
        @"Run this command in PowerShell on this PC, then try again: & 'C:\Users\A Person\AppData\Local\EpicMcp\current\Epic.Mcp.Host.exe' sign-in --host https://epic.test --client-id client-one")]
    public async Task ReadForServer_RunningProgram_TheSignInRequiredReportNamesTheLineAndTheShellThatRunsIt(string processPath, string instruction)
    {
        // Arrange
        var program = RunningProgram.Of(processPath, InstallFolder);
        HostSettings settings = HostedMode.ReadForServer(Variables("https://epic.test", "client-one", null), program, s_withIndex)!;

        // Act
        string report = HostSignInRequiredException.For(settings).Message;

        // Assert
        await Assert.That(report).EndsWith(instruction);
    }

    /// <summary>
    /// Source text may leave this PC only for the host that the person named in the setting, and the instruction names it.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C01")]
    [Arguments(null, false)]
    [Arguments("", false)]
    [Arguments("true", false)]
    [Arguments("https://other.test", false)]
    [Arguments("https://epic.test:8443", false)]
    [Arguments("https://epic.test", true)]
    [Arguments(" https://EPIC.test/ ", true)]
    public async Task Read_SourceTextSetting_AllowsOnlyTheHostThatItNames(string? value, bool expected)
    {
        // Act
        HostSettings settings = HostedMode.ReadForServer(name => name == "EPIC_HOSTED_SOURCE_TEXT" ? value : Variables("https://epic.test", "client-one", null)(name),
            RunningProgram.Of(Path.Combine(InstallFolder, "Epic.Mcp.Host.exe"), InstallFolder), s_withIndex)!;

        // Assert
        await Assert.That(settings.SourceTextAllowed).IsEqualTo(expected);
        await Assert.That(settings.SourceTextInstruction!).Contains("EPIC_HOSTED_SOURCE_TEXT to https://epic.test");
    }

    // The commands read only the settings of connected mode, so any other read fails the test.
    private static Func<string, string?> Variables(string? address, string? clientId) => name => name switch
    {
        "EPIC_HOSTED_URL" => address,
        "EPIC_HOSTED_CLIENT_ID" => clientId,
        "EPIC_HOSTED_SOURCE_TEXT" => null,
        _ => throw new InvalidOperationException($"Unexpected variable {name}.")
    };

    private static Func<string, string?> Variables(string? address, string? clientId, string? workspaceLimit) => name => name switch
    {
        "MCP_ALLOWED_WORKSPACES" => workspaceLimit,
        _ => Variables(address, clientId)(name)
    };
}
