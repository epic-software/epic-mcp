using Epic.Modules.Workspace;
using Epic.Testing;

namespace Epic.UnitTests.Launch;

/// <summary>
/// Verifies that the Workspace module takes as the host of the view only an origin, because its resource puts that text
/// into the content security policy of the page as it is.
/// </summary>
public sealed class WorkspaceModuleHostOriginTests
{
    private static WorkspaceModule Sut(string hostOrigin) =>
        new(NoDatabase.Path, [WorkspaceModule.ModuleId, "index"], null, indexConnected: true, hostOrigin);

    /// <summary>
    /// An https origin in the form a browser writes it, with or without a port other than 443, is taken.
    /// </summary>
    /// <param name="hostOrigin">The origin.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    [Arguments("https://epic.test")]
    [Arguments("https://epic.test:8443")]
    [Arguments("https://xn--bcher-kva.example")]
    [Arguments("https://localhost")]
    [Arguments("https://epic.example.")]
    public async Task Create_HttpsOrigin_IsTaken(string hostOrigin)
    {
        // Arrange

        // Act
        Func<WorkspaceModule> act = () => Sut(hostOrigin);

        // Assert
        await Assert.That(act).ThrowsNothing();
    }

    /// <summary>
    /// Text that is no https origin in the form a browser writes it is refused: upper case, the default port stated, an
    /// empty port, a closing slash, a host name outside ASCII, an IP address, another scheme, no scheme, user
    /// information, a path, a query, a fragment, a wildcard, white space, an empty host and empty text.
    /// </summary>
    /// <param name="hostOrigin">The text that is no origin.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    [Arguments("HTTPS://epic.test")]
    [Arguments("https://EPIC.test")]
    [Arguments("https://epic.test:443")]
    [Arguments("https://epic.test:")]
    [Arguments("https://epic.test/")]
    [Arguments("https://bücher.example")]
    [Arguments("https://[::1]")]
    [Arguments("https://192.0.2.1")]
    [Arguments("http://epic.test")]
    [Arguments("wss://epic.test")]
    [Arguments("epic.test")]
    [Arguments("//epic.test")]
    [Arguments("https://person@epic.test")]
    [Arguments("https://person:secret@epic.test")]
    [Arguments("https://epic.test/api")]
    [Arguments("https://epic.test//")]
    [Arguments("https://epic.test?view=index")]
    [Arguments("https://epic.test/?view=index")]
    [Arguments("https://epic.test#view")]
    [Arguments("https://*.epic.test")]
    [Arguments("https://*")]
    [Arguments("https://epic.test https://other.test")]
    [Arguments(" https://epic.test")]
    [Arguments("https://epic.test\\api")]
    [Arguments("https://")]
    [Arguments("")]
    public async Task Create_TextThatIsNoHttpsOrigin_IsRefused(string hostOrigin)
    {
        // Arrange

        // Act
        Func<WorkspaceModule> act = () => Sut(hostOrigin);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
    }
}
