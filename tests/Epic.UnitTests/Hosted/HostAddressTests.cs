using Epic.Infra.Hosted.Addressing;
using Epic.Testing;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks which configured values are admitted as the address of a host, and that no path leads off that host.
/// </summary>
public sealed class HostAddressTests
{
    [Test]
    [EpicRequirement("REQ-C07")]
    [Arguments("https://epic.test", "https://epic.test/")]
    [Arguments("https://epic.test/", "https://epic.test/")]
    [Arguments("https://EPIC.test:8443", "https://epic.test:8443/")]
    public async Task TryCreate_HttpsOrigin_IsAdmitted(string value, string origin)
    {
        // Act
        bool admitted = HostAddress.TryCreate(value, out HostAddress? address, out string? problem);

        // Assert
        await Assert.That((admitted, address?.Origin.AbsoluteUri, problem)).IsEqualTo((true, origin, null));
    }

    [Test]
    [EpicRequirement("REQ-C07")]
    [Arguments(null, "it is not an absolute address")]
    [Arguments("", "it is not an absolute address")]
    [Arguments("epic.test", "it is not an absolute address")]
    [Arguments("/api", "it is not an absolute address")]
    [Arguments("http://epic.test", "it does not use HTTPS")]
    [Arguments("http://localhost:5000", "it does not use HTTPS")]
    [Arguments("ftp://epic.test", "it does not use HTTPS")]
    [Arguments("https://person:secret@epic.test", "it has more than a host name and a port")]
    [Arguments("https://epic.test/base", "it has more than a host name and a port")]
    [Arguments("https://epic.test/?tenant=one", "it has more than a host name and a port")]
    [Arguments("https://epic.test/#part", "it has more than a host name and a port")]
    public async Task TryCreate_AnythingElse_IsRefusedWithItsProblem(string? value, string expected)
    {
        // Act
        bool admitted = HostAddress.TryCreate(value, out HostAddress? address, out string? problem);

        // Assert
        await Assert.That((admitted, address, problem)).IsEqualTo((false, null, expected));
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("/api/index/catalog", "https://epic.test/api/index/catalog")]
    [Arguments("/api/index/a%20b/sources", "https://epic.test/api/index/a%20b/sources")]
    [Arguments("/api/index/%C3%A9%2F%3F%23/sources", "https://epic.test/api/index/%C3%A9%2F%3F%23/sources")]
    public async Task Resolve_EscapedAbsolutePath_StaysOnTheHost(string path, string expected)
    {
        // Arrange
        HostAddress address = Address();

        // Act
        Uri target = address.Resolve(path);

        // Assert
        await Assert.That(target.AbsoluteUri).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("api/index/catalog")]
    [Arguments("//other.test/api/index/catalog")]
    [Arguments("https://other.test/api/index/catalog")]
    [Arguments("/api/index/../../admin")]
    [Arguments("/api/index/./catalog")]
    [Arguments("/api/index/catalog?as=someone")]
    [Arguments("/api/index/catalog#part")]
    [Arguments("/\\other.test/api")]
    public async Task Resolve_PathThatLeavesOrChanges_IsRefused(string path)
    {
        // Arrange
        HostAddress address = Address();

        // Act
        Action act = () => address.Resolve(path);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task Resolve_PathWithQueryValues_EscapesEveryNameAndValue()
    {
        // Arrange
        HostAddress address = Address();
        KeyValuePair<string, string>[] query = [new("maxBytes", "4194304"), new("after", "d.a b&c=d/é?#"), new("x&y", "//other.test")];

        // Act
        Uri target = address.Resolve("/api/index/catalog", query);

        // Assert
        await Assert.That(target.AbsoluteUri).IsEqualTo(
            "https://epic.test/api/index/catalog?maxBytes=4194304&after=d.a%20b%26c%3Dd%2F%C3%A9%3F%23&x%26y=%2F%2Fother.test");
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task Resolve_PathWithoutQueryValues_IsThePathAlone()
    {
        // Arrange
        HostAddress address = Address();

        // Act
        Uri target = address.Resolve("/api/index/catalog", []);

        // Assert
        await Assert.That(target.AbsoluteUri).IsEqualTo("https://epic.test/api/index/catalog");
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task Resolve_PathThatCarriesAQueryItselfBesideQueryValues_IsRefused()
    {
        // Arrange
        HostAddress address = Address();

        // Act
        Action act = () => address.Resolve("/api/index/catalog?as=someone", [new("maxBytes", "1")]);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments("https://epic.test/any/path", true)]
    [Arguments("https://EPIC.TEST:443/", true)]
    [Arguments("https://epic.test:8443/", false)]
    [Arguments("http://epic.test/", false)]
    [Arguments("https://sub.epic.test/", false)]
    [Arguments("https://epic.test.other.test/", false)]
    public async Task Owns_Address_ComparesSchemeHostAndPort(string candidate, bool expected)
    {
        // Arrange
        HostAddress address = Address();

        // Act
        bool owns = address.Owns(new Uri(candidate));

        // Assert
        await Assert.That(owns).IsEqualTo(expected);
    }

    private static HostAddress Address() =>
        HostAddress.TryCreate("https://epic.test", out HostAddress? address, out _) ? address : throw new InvalidOperationException();
}
