using Epic.Infra.Hosted.Addressing;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;
using Epic.Testing;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks how the two settings of connected mode are read at start.
/// </summary>
public sealed class HostedModeTests
{
    [Test]
    [EpicRequirement("REQ-C03")]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public async Task Read_NoAddress_MeansStandaloneAndIgnoresTheClientId(string? address)
    {
        // Act
        HostSettings? settings = HostedMode.Read(Variables(address, "client-one"));

        // Assert
        await Assert.That(settings).IsNull();
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task Read_AddressAndClientId_GivesBothTrimmed()
    {
        // Act
        HostSettings? settings = HostedMode.Read(Variables(" https://epic.test ", " client-one "));

        // Assert
        await Assert.That((settings?.Address.Origin.AbsoluteUri, settings?.ClientId)).IsEqualTo(("https://epic.test/", "client-one"));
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
        Action act = () => HostedMode.Read(Variables(address, clientId));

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
        Action act = () => HostedMode.Read(Variables("http://person:secret-value@epic.test", "client-one"));

        // Assert
        ModuleException failure = (await Assert.That(act).ThrowsExactly<ModuleException>())!;
        await Assert.That(failure.Message).DoesNotContain("secret-value");
    }

    private static Func<string, string?> Variables(string? address, string? clientId) => name => name switch
    {
        "EPIC_HOSTED_URL" => address,
        "EPIC_HOSTED_CLIENT_ID" => clientId,
        _ => throw new InvalidOperationException($"Unexpected variable {name}.")
    };
}
