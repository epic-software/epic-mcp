using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host that repeats the credential it was sent, that a failure hands on nothing of an
/// access token: not from the message of the answer, not from its trace ID, not for the token that was sent first and
/// not for the one a renewal produced. The failure is what a person, a model and the log get of such an answer.
/// </summary>
public sealed class RemoteIndexEchoedTokenTests : IDisposable
{
    // Both have the form that a trace ID may have: letters, digits and hyphens.
    private const string First = "marker-first-0af7651916cd43dd8448eb21";
    private const string Renewed = "marker-renewed-4bf92f3577b34da6a3ce92";
    private const string TraceId = "5b8aa5a2d2c872e8321cf37308d69df2";
    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_folder = new("40000000-0000-0000-0000-0000000000a2");
    private static readonly Guid s_upload = new("40000000-0000-0000-0000-0000000000a3");
    private readonly ScriptedHost _host = new();
    private readonly List<string> _sent = [];

    private ConnectedIndex Sut => new(_host, new FixedHostTokens(First, Renewed));

    /// <summary>
    /// Releases the scripted host. The connection of a test releases it too, and a second time changes nothing.
    /// </summary>
    public void Dispose() => _host.Dispose();

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments(400)]
    [Arguments(403)]
    [Arguments(404)]
    [Arguments(409)]
    [Arguments(418)]
    [Arguments(429)]
    [Arguments(500)]
    [Arguments(503)]
    public async Task SourcesAsync_FailureThatRepeatsTheTokenInMessageAndTraceId_HandsOnNothingOfIt(int status, CancellationToken cancellationToken)
    {
        // Arrange
        // A read is sent once more after some statuses, so the answer is scripted twice.
        Fails(status, Repeated, Repeated);
        Fails(status, Repeated, Repeated);
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That(failure.ToString()).DoesNotContain(First);
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments(400)]
    [Arguments(403)]
    [Arguments(404)]
    [Arguments(409)]
    [Arguments(429)]
    [Arguments(500)]
    [Arguments(502)]
    [Arguments(503)]
    public async Task UploadAsync_FailureThatRepeatsTheTokenInMessageAndTraceId_HandsOnNothingOfIt(int status, CancellationToken cancellationToken)
    {
        // Arrange
        Fails(status, Repeated, Repeated);
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Documents.UploadAsync(Upload(), cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That(failure.ToString()).DoesNotContain(First);
    }

    /// <summary>
    /// The host refuses the first token, local Epic renews it, and the refusal that follows repeats both tokens: the
    /// one in its message that the earlier request carried, and the renewed one.
    /// </summary>
    /// <param name="status">The status of the failure that follows the renewal.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments(400)]
    [Arguments(403)]
    [Arguments(500)]
    public async Task CreateFolderAsync_FailureAfterARenewalThatRepeatsBothTokens_HandsOnNothingOfEither(int status, CancellationToken cancellationToken)
    {
        // Arrange
        Fails(401, static _ => "", static _ => "");
        Fails(status, Repeated, static sent => sent[^1]);
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Catalogs.CreateFolderAsync(s_workspace, "research", "Sources", cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That(_sent).IsEquivalentTo([First, Renewed]);
        await Assert.That(failure.ToString()).DoesNotContain(First).And.DoesNotContain(Renewed);
    }

    /// <summary>
    /// A message is shortened and stripped of control characters before it goes on. Neither may make a token pass:
    /// a token that the shortening would cut, one that a removed control character had broken in two, and a part of
    /// a token that the host itself cut.
    /// </summary>
    /// <param name="form">How the message of the host holds the token.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("cut by the shortening")]
    [Arguments("broken by a control character")]
    [Arguments("cut by the host")]
    public async Task CreateFolderAsync_MessageThatHoldsTheTokenInAnotherForm_HandsOnNoPartOfIt(string form, CancellationToken cancellationToken)
    {
        // Arrange
        string message = form switch
        {
            "cut by the shortening" => $"{new string('x', 280)} {First}",
            "broken by a control character" => $"Not accepted: {First[..10]}{(char)7}{First[10..]}",
            _ => $"Not accepted: {First[..20]} and so on."
        };
        Fails(400, _ => message, static _ => "");
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Catalogs.CreateFolderAsync(s_workspace, "research", "Sources", cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That(failure.ToString()).DoesNotContain(First[..12]);
    }

    /// <summary>
    /// Each text of an answer is judged on its own: a message that repeats the token is replaced by the words of local
    /// Epic, and the trace ID next to it, which does not, is still named. The cause for the log says that text was left out.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task SourcesAsync_MessageRepeatsTheTokenAndTheTraceIdDoesNot_SaysItsOwnWordsAndKeepsTheTraceId(CancellationToken cancellationToken)
    {
        // Arrange
        Fails(503, Repeated, static _ => TraceId);
        Fails(503, Repeated, static _ => TraceId);
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That((failure.Message, failure.InnerException?.Message)).IsEqualTo((
            $"The host cannot use its storage now. The trace ID of the host is {TraceId}.",
            "The host answered with status 503. Text of the answer repeated the access token and was left out."));
    }

    /// <summary>
    /// A message that holds no token is still the message of the host, also after a renewal.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C02")]
    public async Task CreateFolderAsync_ValidationFailureWithoutATokenAfterARenewal_PassesTheHostsMessageOn(CancellationToken cancellationToken)
    {
        // Arrange
        Fails(401, static _ => "", static _ => "");
        Fails(400, static _ => "A folder name cannot contain '/'.", static _ => "");
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Catalogs.CreateFolderAsync(s_workspace, "research", "Sources/Nested", cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That(failure.Message).IsEqualTo("A folder name cannot contain '/'.");
    }

    // What a host that repeats credentials writes: every token it has been sent so far.
    private static string Repeated(IReadOnlyList<string> sent) => $"Not accepted: {string.Join(' ', sent)}";

    // Scripts one failure answer. Its message and its trace ID are made from the tokens the host has been sent so far,
    // the token of this request last.
    private void Fails(int status, Func<IReadOnlyList<string>, string> message, Func<IReadOnlyList<string>, string> traceId) =>
        _host.Answer((request, _) =>
        {
            _sent.Add(request.Headers.Authorization!.Parameter!);
            string body = JsonSerializer.Serialize(new { message = message(_sent), traceId = traceId(_sent), writeOutcome = (string?)null });
            return Task.FromResult(ScriptedHost.Response(status, Encoding.UTF8.GetBytes(body), "application/json; charset=utf-8"));
        });

    private static UploadCommand Upload() =>
        new(s_upload, new(s_workspace, "research"), s_folder, "evidence.md", null, "Evidence", null, "# Evidence");
}
