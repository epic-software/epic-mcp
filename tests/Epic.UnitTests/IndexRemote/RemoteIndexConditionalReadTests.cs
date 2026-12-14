using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, how the read of a document uses the entity tag of a host: what local Epic sends
/// for a text it holds, when it gives that text out, and that the host is asked at every read.
/// </summary>
public sealed class RemoteIndexConditionalReadTests
{
    private const string Markdown = "text/markdown; charset=utf-8";
    private const string IfNoneMatch = "If-None-Match";
    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000a1");

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task ReadMarkdownAsync_TextTheHostStillHas_IsAskedForByItsTagAndGivenFromMemory(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, Tagged("\"v1\""), "# One", Markdown).Answer(304, Tagged("\"v1\""));
        await using var index = new ConnectedIndex(host);
        string first = await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Act
        string second = await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Assert
        await Assert.That((first, second)).IsEqualTo(("# One", "# One"));
        await Assert.That(host.Headers.Select(static headers => headers.GetValueOrDefault(IfNoneMatch))).IsEquivalentTo([null, "\"v1\""]);
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task ReadMarkdownAsync_TextThatChangedOnTheHost_ReplacesTheOneThatWasKept(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, Tagged("\"v1\""), "# One", Markdown).Answer(200, Tagged("\"v2\""), "# Two", Markdown)
            .Answer(304, Tagged("\"v2\""));
        await using var index = new ConnectedIndex(host);
        await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);
        string changed = await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Act
        string unchanged = await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Assert
        await Assert.That((changed, unchanged)).IsEqualTo(("# Two", "# Two"));
        await Assert.That(host.Headers.Select(static headers => headers.GetValueOrDefault(IfNoneMatch))).IsEquivalentTo([null, "\"v1\"", "\"v2\""]);
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    [Arguments(null)]
    [Arguments("W/\"v1\"")]
    [Arguments("v1")]
    public async Task ReadMarkdownAsync_HostThatGivesNoStrongTag_IsAskedForTheWholeTextEveryTime(string? tag, CancellationToken cancellationToken)
    {
        // Arrange
        Dictionary<string, string> headers = tag is null ? [] : Tagged(tag);
        ScriptedHost host = new ScriptedHost().Answer(200, headers, "# One", Markdown).Answer(200, headers, "# One", Markdown);
        await using var index = new ConnectedIndex(host);
        await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Act
        string second = await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Assert
        await Assert.That(second).IsEqualTo("# One");
        await Assert.That(host.Headers.Select(static headers => headers.ContainsKey(IfNoneMatch))).IsEquivalentTo([false, false]);
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task ReadMarkdownAsync_AnotherDocument_IsNotAskedForByTheTagOfTheFirst(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, Tagged("\"v1\""), "# One", Markdown).Answer(200, Tagged("\"v1\""), "# Other", Markdown);
        await using var index = new ConnectedIndex(host);
        await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Act
        string other = await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abce", cancellationToken);

        // Assert
        await Assert.That(other).IsEqualTo("# Other");
        await Assert.That(host.Headers[1].ContainsKey(IfNoneMatch)).IsFalse();
    }

    [Test]
    [EpicRequirement("REQ-C04")]
    [Arguments(403, typeof(IndexAccessDeniedException))]
    [Arguments(404, typeof(IndexNotFoundException))]
    [Arguments(500, typeof(IndexStorageException))]
    public async Task ReadMarkdownAsync_HostRefusesATextThatIsKept_ReportsTheRefusalAndGivesNothingFromMemory(int status, Type expected,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, Tagged("\"v1\""), "# One", Markdown).Answer(status);
        await using var index = new ConnectedIndex(host);
        await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Act
        Func<Task> act = () => index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That(failure.GetType()).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("REQ-C04")]
    public async Task ReadMarkdownAsync_HostCannotBeReachedForATextThatIsKept_IsUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        var refused = new HttpRequestException(HttpRequestError.ConnectionError, "refused");
        ScriptedHost host = new ScriptedHost().Answer(200, Tagged("\"v1\""), "# One", Markdown).Fail(refused).Fail(refused);
        await using var index = new ConnectedIndex(host);
        await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Act
        Func<Task> act = () => index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task ReadMarkdownAsync_NotModifiedForATextThatIsNotKept_IsUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(304, Tagged("\"v1\"")).Answer(304, Tagged("\"v1\""));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(null)]
    [Arguments("W/\"v1\"")]
    [Arguments("\"v2\"")]
    public async Task ReadMarkdownAsync_NotModifiedWithoutTheHeldStrongTag_IsUnavailable(string? tag, CancellationToken cancellationToken)
    {
        ScriptedHost host = new ScriptedHost().Answer(200, Tagged("\"v1\""), "# One", Markdown)
            .Answer(304, tag is null ? [] : Tagged(tag));
        await using var index = new ConnectedIndex(host);
        await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        Func<Task> read = () => index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        await Assert.That(read).ThrowsExactly<IndexStorageException>();
        await Assert.That(host.Headers[1][IfNoneMatch]).IsEqualTo("\"v1\"");
    }

    private static Dictionary<string, string> Tagged(string tag) => new() { ["ETag"] = tag };
}
