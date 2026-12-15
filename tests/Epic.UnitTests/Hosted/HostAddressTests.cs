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

    /// <summary>
    /// The origin for a page is the text a browser gives as the origin of the host: lower case, an internationalized
    /// name in punycode, and the port only when it is not 443.
    /// </summary>
    /// <param name="value">The configured address.</param>
    /// <param name="expected">The origin for a page.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    [Arguments("https://epic.test", "https://epic.test")]
    [Arguments("https://EPIC.Test/", "https://epic.test")]
    [Arguments("https://epic.test:443", "https://epic.test")]
    [Arguments("https://epic.test:8443", "https://epic.test:8443")]
    [Arguments("https://bücher.example", "https://xn--bcher-kva.example")]
    [Arguments("https://BÜCHER.example:8443", "https://xn--bcher-kva.example:8443")]
    [Arguments("https://localhost", "https://localhost")]
    [Arguments("https://epic.example.", "https://epic.example.")]
    public async Task BrowserOrigin_HostName_IsTheOriginABrowserWrites(string value, string expected)
    {
        // Arrange
        HostAddress address = HostAddress.TryCreate(value, out HostAddress? admitted, out _) ? admitted : throw new InvalidOperationException();

        // Act
        string? actual = address.BrowserOrigin;

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>
    /// A host given as an IP address has no origin for a page: the connection policy of a page does not match an IP
    /// address as a source, apart from the special case of the loopback address, so no page is pointed at it.
    /// </summary>
    /// <param name="value">The configured address.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    [Arguments("https://[::1]")]
    [Arguments("https://[2001:db8::1]:8443")]
    [Arguments("https://192.0.2.1")]
    public async Task BrowserOrigin_IpAddress_IsNone(string value)
    {
        // Arrange
        HostAddress address = HostAddress.TryCreate(value, out HostAddress? admitted, out _) ? admitted : throw new InvalidOperationException();

        // Act
        string? actual = address.BrowserOrigin;

        // Assert
        await Assert.That(actual).IsNull();
    }

    /// <summary>
    /// The name of the host as the tools give it to the person keeps an internationalized name as it was configured.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task ToString_InternationalizedName_KeepsTheName()
    {
        // Arrange
        HostAddress address = HostAddress.TryCreate("https://bücher.example", out HostAddress? admitted, out _) ? admitted : throw new InvalidOperationException();

        // Act
        string actual = address.ToString();

        // Assert
        await Assert.That(actual).IsEqualTo("https://bücher.example");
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
