using Epic.Index;
using Epic.Index.Domain;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, which failure of <c>Epic.Index</c> each failure of the host or of the connection
/// becomes, and what of the host's message reaches a person.
/// </summary>
public sealed class RemoteIndexFailureTests
{
    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_folder = new("40000000-0000-0000-0000-0000000000a2");
    private static readonly Guid s_upload = new("40000000-0000-0000-0000-0000000000a3");

    [Test]
    [EpicRequirement("REQ-C02")]
    [Arguments(400, typeof(IndexRuleException))]
    [Arguments(403, typeof(IndexAccessDeniedException))]
    [Arguments(404, typeof(IndexNotFoundException))]
    [Arguments(409, typeof(IndexConflictException))]
    [Arguments(413, typeof(IndexRuleException))]
    [Arguments(429, typeof(IndexThrottledException))]
    [Arguments(500, typeof(IndexStorageException))]
    [Arguments(503, typeof(IndexStorageException))]
    [Arguments(418, typeof(IndexStorageException))]
    public async Task SourcesAsync_FailureStatus_BecomesTheFailureOfThatKind(int status, Type expected, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(status).Answer(status);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That(failure.GetType()).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    [Arguments(400, null, typeof(IndexRuleException))]
    [Arguments(403, null, typeof(IndexAccessDeniedException))]
    [Arguments(404, """{"message":"No such folder.","writeOutcome":"NotCommitted"}""", typeof(UploadDestinationNotFoundException))]
    [Arguments(404, """{"message":"No such workspace.","writeOutcome":"Rejected"}""", typeof(IndexNotFoundException))]
    [Arguments(404, null, typeof(IndexNotFoundException))]
    [Arguments(409, """{"message":"Another upload has this ID.","writeOutcome":"NotCommitted"}""", typeof(UploadConflictException))]
    [Arguments(409, """{"message":"Already there.","writeOutcome":"Rejected"}""", typeof(IndexConflictException))]
    [Arguments(409, null, typeof(IndexConflictException))]
    [Arguments(429, null, typeof(IndexThrottledException))]
    [Arguments(500, """{"message":"The store did not confirm.","writeOutcome":"Unknown"}""", typeof(IndexCommitUnknownException))]
    [Arguments(500, """{"message":"The request failed.","traceId":"abc","writeOutcome":null}""", typeof(IndexCommitUnknownException))]
    [Arguments(500, null, typeof(IndexCommitUnknownException))]
    [Arguments(502, null, typeof(IndexCommitUnknownException))]
    [Arguments(503, null, typeof(IndexCommitUnknownException))]
    [Arguments(503, """{"message":"Storage is down.","writeOutcome":"Rejected"}""", typeof(IndexStorageException))]
    [Arguments(503, """{"message":"Storage is down.","writeOutcome":"NotCommitted"}""", typeof(IndexStorageException))]
    [Arguments(504, null, typeof(IndexCommitUnknownException))]
    public async Task UploadAsync_FailureStatus_BecomesTheFailureOfThatKind(int status, string? body, Type expected, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(status, body);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Documents.UploadAsync(Upload(), cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That((failure.GetType(), host.Requests.Count)).IsEqualTo((expected, 1));
    }

    [Test]
    [EpicRequirement("REQ-C02")]
    [Arguments(404, typeof(IndexNotFoundException))]
    [Arguments(409, typeof(IndexConflictException))]
    public async Task CreateFolderAsync_NotFoundOrConflict_IsNotAnUploadFailure(int status, Type expected, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(status);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.CreateFolderAsync(s_workspace, "research", "Sources", cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That(failure.GetType()).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("REQ-C02")]
    public async Task CreateFolderAsync_ValidationFailureWithAMessage_PassesTheHostsMessageOn(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(400,
            """{"code":"MOD103","failure":"Validation","message":"A folder name cannot contain '/'.","writeOutcome":"Rejected"}""");
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.CreateFolderAsync(s_workspace, "research", "Sources/Nested", cancellationToken);

        // Assert
        IndexRuleException failure = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(failure.Message).IsEqualTo("A folder name cannot contain '/'.");
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task SourcesAsync_LongMessageWithControlCharacters_ReachesAPersonAsOneShortLine(CancellationToken cancellationToken)
    {
        // Arrange
        string message = "First line.\\r\\n\\u0007Second\\tline. " + new string('x', 400);
        ScriptedHost host = new ScriptedHost().Answer(404, $$"""{"message":"{{message}}"}""");
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        IndexNotFoundException failure = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(failure.Message).IsEqualTo("First line. Second line. " + new string('x', 272) + "...");
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task SourcesAsync_Forbidden_SaysThatTheHostRefused(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(403,
            """{"code":"MOD106","failure":"Forbidden","message":"Index access is not authorized.","writeOutcome":null}""");
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        IndexAccessDeniedException failure = (await Assert.That(act).ThrowsExactly<IndexAccessDeniedException>())!;
        await Assert.That(failure.Message).IsEqualTo("The host refused this operation: Index access is not authorized.");
    }

    [Test]
    [EpicRequirement("REQ-C02")]
    [Arguments("0af7651916cd43dd8448eb211c80319c", true)]
    [Arguments("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01", true)]
    [Arguments("<script>alert(1)</script>", false)]
    [Arguments("trace id with spaces", false)]
    public async Task SourcesAsync_UnexpectedFailure_NamesTheTraceIdOnlyWhenItLooksLikeOne(string traceId, bool named, CancellationToken cancellationToken)
    {
        // Arrange
        string body = $$"""{"message":"The request failed. Report it with the trace ID.","traceId":"{{traceId}}","writeOutcome":null}""";
        ScriptedHost host = new ScriptedHost().Answer(500, body);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message.Contains(traceId, StringComparison.Ordinal)).IsEqualTo(named);
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task CatalogAsync_NobodySignedIn_IsRefusedWithTheSignInInstructionAndSendsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        await using var index = new ConnectedIndex(host, new FixedHostTokens(null));

        // Act
        Func<Task> act = () => index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        IndexAccessDeniedException failure = (await Assert.That(act).ThrowsExactly<IndexAccessDeniedException>())!;
        await Assert.That(failure.Message).StartsWith("Sign-in required.");
        await Assert.That(failure.InnerException).IsTypeOf<HostSignInRequiredException>();
        await Assert.That(host.Requests).IsEmpty();
    }

    /// <summary>
    /// The server that the person signs in at does not renew the sign-in now. The host has no part in that, so the
    /// person is told what did not work and how to sign in again when it does not pass.
    /// </summary>
    /// <param name="writes">True for a write, false for a read.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Call_SignInCannotBeRenewedNow_SaysThatAndHowToSignInAgain(bool writes, CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        await using var index = new ConnectedIndex(host, new SignInThatIsNotRenewed());

        // Act
        Func<Task> act = writes
            ? () => index.Documents.UploadAsync(Upload(), cancellationToken)
            : () => index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message).IsEqualTo("The sign-in for https://epic.test could not be renewed now, so this request was not sent. "
            + $"Try again in a moment. If this keeps happening, sign in again: run this command in a terminal on this PC: {ConnectedIndex.SignInCommand}");
        await Assert.That(((failure.InnerException as HostUnavailableException)?.Reason, host.Requests.Count))
            .IsEqualTo(((HostUnavailableReason?)HostUnavailableReason.SignInUnavailable, 0));
        await Assert.That(failure.Reason).IsEqualTo(IndexStorageFailureReason.SignInUnavailable);
    }

    [Test]
    [EpicRequirement("REQ-C04")]
    public async Task CatalogAsync_HostNeverAnswers_IsUnavailableAfterOneRepeatAndKeepsTheCause(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost()
            .Fail(new HttpRequestException(HttpRequestError.ConnectionError, "refused"))
            .Fail(new HttpRequestException(HttpRequestError.ConnectionError, "refused"));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.InnerException).IsTypeOf<HostUnavailableException>();
        await Assert.That(failure.Reason).IsEqualTo(IndexStorageFailureReason.HostUnreachable);
        await Assert.That(host.Requests.Count).IsEqualTo(2);
    }

    /// <summary>
    /// A fetch leaves a copy of an index on this PC, and that copy needs no host. So the person who cannot reach the
    /// host is told how the copy is read.
    /// </summary>
    /// <param name="writes">True for a write, false for a read.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C04")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Call_NoConnection_SaysThatACopyOnThisPcCanStillBeRead(bool writes, CancellationToken cancellationToken)
    {
        // Arrange
        var refused = new HttpRequestException(HttpRequestError.ConnectionError, "refused");
        ScriptedHost host = new ScriptedHost().Fail(refused).Fail(refused);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = writes
            ? () => index.Documents.UploadAsync(Upload(), cancellationToken)
            : () => index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message).IsEqualTo(
            "The host could not be used, so nothing was read or stored. An index with a copy on this PC can still be read with storage: local.");
    }

    [Test]
    [EpicRequirement("REQ-C04")]
    public async Task UploadAsync_NoConnection_IsUnavailableBecauseNothingLeft(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Fail(new HttpRequestException(HttpRequestError.ConnectionError, "refused"));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Documents.UploadAsync(Upload(), cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    public async Task UploadAsync_ConnectionLostAfterSending_LeavesTheOutcomeUnknownAndIsNotRepeated(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Fail(new IOException("The connection was closed."));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Documents.UploadAsync(Upload(), cancellationToken);

        // Assert
        IndexCommitUnknownException failure = (await Assert.That(act).ThrowsExactly<IndexCommitUnknownException>())!;
        await Assert.That(failure.InnerException).IsTypeOf<HostUnavailableException>();
        await Assert.That(host.Requests.Count).IsEqualTo(1);
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments("7", 7, "Wait 7 seconds, then repeat the call with the same arguments.")]
    [Arguments("1", 1, "Wait 1 second, then repeat the call with the same arguments.")]
    [Arguments("0", 1, "Wait 1 second, then repeat the call with the same arguments.")]
    [Arguments("86400", 3600, "Wait 3600 seconds, then repeat the call with the same arguments.")]
    public async Task SourcesAsync_ThrottledWithATimeToWait_CarriesTheTimeWithinBoundsAndNamesIt(string retryAfter, int seconds, string advice,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(429, new Dictionary<string, string> { ["Retry-After"] = retryAfter },
            """{"code":"MOD107","failure":"Throttled","message":"Slow down, access-token-one.","writeOutcome":null}""");
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        IndexThrottledException failure = (await Assert.That(act).ThrowsExactly<IndexThrottledException>())!;
        await Assert.That((failure.RetryAfter, failure.Message, host.Requests.Count)).IsEqualTo(((TimeSpan?)TimeSpan.FromSeconds(seconds),
            $"The host is handling too many requests, so it did not carry this one out. {advice}", 1));
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(null)]
    [Arguments("Wed, 21 Oct 2037 07:28:00 GMT")]
    [Arguments("soon")]
    [Arguments("-5")]
    public async Task UploadAsync_ThrottledWithoutASecondsCount_CarriesNoTimeAndSaysToTryLater(string? retryAfter, CancellationToken cancellationToken)
    {
        // Arrange
        Dictionary<string, string> headers = retryAfter is null ? [] : new() { ["Retry-After"] = retryAfter };
        ScriptedHost host = new ScriptedHost().Answer(429, headers);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Documents.UploadAsync(Upload(), cancellationToken);

        // Assert
        IndexThrottledException failure = (await Assert.That(act).ThrowsExactly<IndexThrottledException>())!;
        await Assert.That((failure.RetryAfter, failure.Message, host.Requests.Count)).IsEqualTo(((TimeSpan?)null,
            "The host is handling too many requests, so it did not carry this one out. Try again later.", 1));
    }

    private static UploadCommand Upload() =>
        new(s_upload, new(s_workspace, "research"), s_folder, "evidence.md", null, "Evidence", null, "# Evidence");

    // A token source whose kept sign-in is about to expire while the server that renews it cannot be reached.
    private sealed class SignInThatIsNotRenewed : IHostAccessTokens
    {
        public ValueTask<HostAccess?> CurrentAsync(CancellationToken cancellationToken) =>
            throw new HostUnavailableException(HostUnavailableReason.SignInUnavailable);

        public ValueTask<HostAccess?> RenewAsync(HostAccess refused, CancellationToken cancellationToken) =>
            throw new HostUnavailableException(HostUnavailableReason.SignInUnavailable);
    }
}
