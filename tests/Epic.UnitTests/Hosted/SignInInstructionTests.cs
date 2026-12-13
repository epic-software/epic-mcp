using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.SignIn;
using Epic.Mcp.Host.Hosted;
using Epic.Testing;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks the reader with which the process tests read the sign-in instruction of the published program, against the
/// report that local Epic writes. The process tests themselves run from one folder only.
/// </summary>
public sealed class SignInInstructionTests
{
    private static (string Program, string Arguments)? Sut(string report) => SignInInstruction.Read(report);

    /// <summary>
    /// The folder of a checkout can hold a space or a single quote. The report then names PowerShell and holds the path
    /// in single quotes with each quote doubled, and the reader gives the path as it is on disk.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("/opt/epic/", "client-one", "client-one")]
    [Arguments(@"C:\src\epic\bin\", "client-one", "client-one")]
    [Arguments(@"C:\src\epic of a person\bin\", "client-one", "client-one")]
    [Arguments(@"C:\src\it's epic\bin\", "client-one", "client-one")]
    [Arguments("C:\\src\\it\u2019s\\bin\\", "client-one", "client-one")]
    [Arguments(@"C:\src\epic\bin\", "@tenant", "\"@tenant\"")]
    [Arguments(@"C:\src\it's epic\bin\", "@tenant", "\"@tenant\"")]
    public async Task Read_TheReportOfAServerThatTheDotnetHostRuns_GivesItsFileAndTheArgumentsAsPrinted(string folder, string clientId, string printedClientId)
    {
        // Arrange
        HostSettings settings = HostedMode.Read(name => name switch
        {
            "EPIC_HOSTED_URL" => "https://epic.test",
            "EPIC_HOSTED_CLIENT_ID" => clientId,
            _ => null
        }, RunningProgram.Of("dotnet", folder))!;
        string report = HostSignInRequiredException.For(settings).Message;

        // Act
        (string Program, string Arguments)? instruction = Sut(report);

        // Assert
        await Assert.That(instruction)
            .IsEqualTo((Path.Combine(folder, "Epic.Mcp.Host.dll"), $"sign-in --host https://epic.test --client-id {printedClientId}")).Because(report);
    }

    /// <summary>
    /// The shell and the quoting go together. Single quotes are for PowerShell only, which reads a single quote inside
    /// them when it is doubled. Local Epic writes no path in double quotes.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("a terminal", "'/opt/epic of a person/Epic.Mcp.Host.dll'")]
    [Arguments("a terminal", "\"/opt/epic of a person/Epic.Mcp.Host.dll\"")]
    [Arguments("a terminal", "/opt/epic of a person/Epic.Mcp.Host.dll")]
    [Arguments("PowerShell", "/opt/epic of a person/Epic.Mcp.Host.dll")]
    [Arguments("PowerShell", "\"/opt/epic of a person/Epic.Mcp.Host.dll\"")]
    [Arguments("PowerShell", "'/opt/it's epic/Epic.Mcp.Host.dll'")]
    public async Task Read_APathInAFormThatTheNamedShellIsNotGiven_GivesNothing(string shell, string program)
    {
        // Act
        (string Program, string Arguments)? instruction =
            Sut($"Run this command in {shell} on this PC, then try again: dotnet {program} sign-in --host https://epic.test --client-id client-one");

        // Assert
        await Assert.That(instruction).IsNull();
    }
}
