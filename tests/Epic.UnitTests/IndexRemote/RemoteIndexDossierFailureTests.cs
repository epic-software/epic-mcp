using Epic.Index;
using Epic.Index.Domain;
using Epic.Infra.Hosted.Http;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, which failure of <c>Epic.Index</c> a refusal of an operation beyond the first
/// slice becomes, and that it is told in words of local Epic: a message of a host can repeat the token it was sent.
/// </summary>
public sealed class RemoteIndexDossierFailureTests
{
    private const string TraceId = "0af7651916cd43dd8448eb211c80319c";

    [Test]
    [EpicRequirement("REQ-C02")]
    [EpicRequirement("REQ-C08")]
    [MethodDataSource(nameof(ReadFailures))]
    public async Task Read_FailureStatus_BecomesTheFailureOfThatKindInLocalWords(string operation, int status, Type expected,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(status, Refusal(null)).Answer(status, Refusal(null));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That(failure.GetType()).IsEqualTo(expected);
        await Assert.That(failure.ToString()).DoesNotContain(ConnectedIndex.Token).And.DoesNotContain(TraceId);
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    [EpicRequirement("REQ-C08")]
    [Arguments(IndexContractOperations.SaveDossier, 400, "Rejected", typeof(IndexRuleException))]
    [Arguments(IndexContractOperations.SaveDossier, 403, "Rejected", typeof(IndexAccessDeniedException))]
    [Arguments(IndexContractOperations.SaveDossier, 404, "Rejected", typeof(IndexNotFoundException))]
    [Arguments(IndexContractOperations.SaveDossier, 409, "Rejected", typeof(IndexConflictException))]
    [Arguments(IndexContractOperations.SaveDossier, 413, null, typeof(IndexRuleException))]
    [Arguments(IndexContractOperations.SaveDossier, 429, null, typeof(IndexThrottledException))]
    [Arguments(IndexContractOperations.SaveDossier, 500, "Unknown", typeof(IndexCommitUnknownException))]
    [Arguments(IndexContractOperations.SaveDossier, 502, null, typeof(IndexCommitUnknownException))]
    [Arguments(IndexContractOperations.SaveDossier, 503, "Rejected", typeof(IndexStorageException))]
    [Arguments(IndexContractOperations.SaveDossier, 201, null, typeof(IndexCommitUnknownException))]
    [Arguments(IndexContractOperations.UploadDossierSource, 400, "Rejected", typeof(IndexRuleException))]
    [Arguments(IndexContractOperations.UploadDossierSource, 404, "NotCommitted", typeof(UploadDestinationNotFoundException))]
    [Arguments(IndexContractOperations.UploadDossierSource, 404, "Rejected", typeof(IndexNotFoundException))]
    [Arguments(IndexContractOperations.UploadDossierSource, 409, "NotCommitted", typeof(UploadConflictException))]
    [Arguments(IndexContractOperations.UploadDossierSource, 409, "Rejected", typeof(IndexConflictException))]
    [Arguments(IndexContractOperations.UploadDossierSource, 413, null, typeof(IndexRuleException))]
    [Arguments(IndexContractOperations.UploadDossierSource, 500, null, typeof(IndexCommitUnknownException))]
    [Arguments(IndexContractOperations.UploadDossierSource, 503, "NotCommitted", typeof(IndexStorageException))]
    [Arguments(IndexContractOperations.AdmitDocument, 400, "Rejected", typeof(IndexRuleException))]
    [Arguments(IndexContractOperations.AdmitDocument, 404, "Rejected", typeof(IndexNotFoundException))]
    [Arguments(IndexContractOperations.AdmitDocument, 409, "Rejected", typeof(IndexConflictException))]
    [Arguments(IndexContractOperations.AdmitDocument, 413, null, typeof(IndexRuleException))]
    [Arguments(IndexContractOperations.AdmitDocument, 504, null, typeof(IndexCommitUnknownException))]
    public async Task Write_FailureStatus_BecomesTheFailureOfThatKindInLocalWordsAndIsNotRepeated(string operation, int status, string? writeOutcome,
        Type expected, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(status, Refusal(writeOutcome));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That((failure.GetType(), host.Requests.Count)).IsEqualTo((expected, 2));
        await Assert.That(failure.ToString()).DoesNotContain(ConnectedIndex.Token).And.DoesNotContain(TraceId);
    }

    /// <summary>
    /// An admission can conflict in two ways, and the person resolves each in another way. A host names which one in a
    /// member of its refusal. From a host that names none, or one that local Epic does not know, the refusal says both.
    /// </summary>
    /// <param name="member">What the host states.</param>
    /// <param name="message">What local Epic says.</param>
    /// <param name="passed">The member that local Epic passes on.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C02")]
    [EpicRequirement("REQ-C08")]
    [Arguments("documentId", "The host holds other content under this document ID.", "documentId")]
    [Arguments("fileName", "The host holds another document with this filename in that folder.", "fileName")]
    [Arguments(ConnectedIndex.Token, "The host holds other content under this document ID, or another document with this filename in that folder.", null)]
    [Arguments(null, "The host holds other content under this document ID, or another document with this filename in that folder.", null)]
    public async Task AdmitDocumentAsync_Conflict_IsToldByTheMemberThatTheHostNames(string? member, string message, string? passed,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(409,
            DossierWire.Json(new { code = "MOD105", failure = "Conflict", message = ConnectedIndex.Token, writeOutcome = "Rejected", member }));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, IndexContractOperations.AdmitDocument, cancellationToken);

        // Assert
        IndexConflictException failure = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That((failure.Message, failure.Member)).IsEqualTo((message, passed));
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    [MethodDataSource(typeof(DossierWire), nameof(DossierWire.Writes))]
    public async Task Write_ConnectionLostAfterSending_LeavesTheOutcomeUnknownAndSaysHowToRepeatIt(string operation, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Fail(new IOException("The connection was closed."));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        IndexCommitUnknownException failure = (await Assert.That(act).ThrowsExactly<IndexCommitUnknownException>())!;
        await Assert.That(failure.InnerException).IsTypeOf<HostUnavailableException>();
        await Assert.That(failure.Message).Contains("does not know whether it was stored. Repeat it with the same");
        await Assert.That(host.Requests.Count).IsEqualTo(2);
    }

    [Test]
    [EpicRequirement("REQ-C04")]
    [MethodDataSource(typeof(DossierWire), nameof(DossierWire.Writes))]
    public async Task Write_NoConnection_IsUnavailableBecauseNothingLeft(string operation, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Fail(new HttpRequestException(HttpRequestError.ConnectionError, "refused"));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [MethodDataSource(typeof(DossierWire), nameof(DossierWire.Operations))]
    public async Task Operation_ThrottledWithATimeToWait_CarriesTheTimeAndIsNotRepeated(string operation, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(429, new Dictionary<string, string> { ["Retry-After"] = "7" }, Refusal("Rejected"));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        IndexThrottledException failure = (await Assert.That(act).ThrowsExactly<IndexThrottledException>())!;
        await Assert.That((failure.RetryAfter, host.Requests.Count)).IsEqualTo(((TimeSpan?)TimeSpan.FromSeconds(7), 2));
        await Assert.That(failure.ToString()).DoesNotContain(ConnectedIndex.Token);
    }

    /// <summary>
    /// Lists each read beyond the first slice with each status that refuses it and the failure it becomes.
    /// </summary>
    /// <returns>The name of the operation, the status and the type of the failure.</returns>
    public static IEnumerable<(string Operation, int Status, Type Expected)> ReadFailures() =>
        from operation in DossierWire.Reads()
        from refusal in new (int Status, Type Expected)[]
        {
            (400, typeof(IndexRuleException)), (403, typeof(IndexAccessDeniedException)), (404, typeof(IndexNotFoundException)),
            (409, typeof(IndexConflictException)), (500, typeof(IndexStorageException)), (503, typeof(IndexStorageException))
        }
        select (operation, refusal.Status, refusal.Expected);

    // A host that is built carelessly: its message repeats the token of the request and names a trace ID.
    private static string Refusal(string? writeOutcome) => DossierWire.Json(new
    {
        message = $"Authorization: Bearer {ConnectedIndex.Token} was refused.",
        traceId = TraceId,
        writeOutcome
    });
}
