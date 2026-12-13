using Epic.Index;
using Epic.Mcp;
using Epic.Modules.Index;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, that what a host states about a write it could not store reaches the failure
/// that the Index module reports, and only with a status with which the contract lets a host state it: local Epic
/// passes the stated outcome on and does not derive it from the status.
/// </summary>
public sealed class RemoteIndexStatedOutcomeTests : IDisposable
{
    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_folder = new("40000000-0000-0000-0000-0000000000a2");
    private static readonly Guid s_upload = new("40000000-0000-0000-0000-0000000000a3");
    private readonly ScriptedHost _host = new();

    private ConnectedIndex Sut => new(_host);

    /// <summary>
    /// Releases the scripted host. The connection of a test releases it too, and a second time changes nothing.
    /// </summary>
    public void Dispose() => _host.Dispose();

    /// <summary>
    /// The first attempt of an upload loses its answer, so nobody knows whether it was stored. The repeat with the
    /// same upload ID is answered by a host whose storage is down and which states that nothing of the upload was
    /// stored. That settles the earlier attempt too, so it must not arrive as a mere refusal of the repeat.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C05")]
    public async Task UploadAsync_UncertainAttemptThenUnavailableThatStatesNotCommitted_SettlesTheUploadAsNotCommitted(
        CancellationToken cancellationToken)
    {
        // Arrange
        _host.Fail(new IOException("The connection was closed.")).Answer(503, Stating("NotCommitted"));
        await using ConnectedIndex index = Sut;

        // Act
        ModuleOperationFailure? first = await FailureAsync(() => index.Documents.UploadAsync(Upload(), cancellationToken));
        ModuleOperationFailure? repeat = await FailureAsync(() => index.Documents.UploadAsync(Upload(), cancellationToken));

        // Assert
        await Assert.That((first?.Failure, first?.WriteOutcome, repeat?.Failure, repeat?.WriteOutcome)).IsEqualTo(
            (ModuleFailure.OutcomeUnknown, (WriteOutcome?)null, ModuleFailure.Unavailable, (WriteOutcome?)WriteOutcome.NotCommitted));
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    [Arguments(429, "NotCommitted", ModuleFailure.Throttled, WriteOutcome.NotCommitted)]
    [Arguments(500, "NotCommitted", ModuleFailure.Unavailable, WriteOutcome.NotCommitted)]
    [Arguments(500, "Rejected", ModuleFailure.Unavailable, WriteOutcome.Rejected)]
    [Arguments(503, "NotCommitted", ModuleFailure.Unavailable, WriteOutcome.NotCommitted)]
    [Arguments(503, "Rejected", ModuleFailure.Unavailable, WriteOutcome.Rejected)]
    [Arguments(504, "NotCommitted", ModuleFailure.Unavailable, WriteOutcome.NotCommitted)]
    public async Task UploadAsync_StorageFailureThatStatesAnOutcome_PassesTheStatedOutcomeOn(int status, string stated, ModuleFailure kind,
        WriteOutcome expected, CancellationToken cancellationToken)
    {
        // Arrange
        _host.Answer(status, Stating(stated));
        await using ConnectedIndex index = Sut;

        // Act
        ModuleOperationFailure? failure = await FailureAsync(() => index.Documents.UploadAsync(Upload(), cancellationToken));

        // Assert
        await Assert.That((failure?.Failure, failure?.WriteOutcome)).IsEqualTo((kind, (WriteOutcome?)expected));
    }

    /// <summary>
    /// The first attempt of an upload loses its answer. The repeat meets a refusal that the contract does not know,
    /// from a gateway or a filter, and its body says that nothing was committed. Nobody looked for the first attempt,
    /// so the failure of the repeat may not say that it is not stored.
    /// </summary>
    /// <param name="operation">The name of an operation that uploads.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C05")]
    [Arguments(IndexContractOperations.Upload)]
    [Arguments(IndexContractOperations.UploadDossierSource)]
    public async Task Upload_UncertainAttemptThenAnotherRefusalThatStatesNotCommitted_LeavesTheFirstAttemptOpen(string operation,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.HostOf(operation).Fail(new IOException("The connection was closed.")).Answer(422, Stating("NotCommitted"));
        await using var index = new ConnectedIndex(host);

        // Act
        ModuleOperationFailure? first = await FailureAsync(() => DossierWire.CallAsync(index, operation, cancellationToken));
        ModuleOperationFailure? repeat = await FailureAsync(() => DossierWire.CallAsync(index, operation, cancellationToken));

        // Assert
        await Assert.That((first?.Failure, first?.WriteOutcome, repeat?.Failure, repeat?.WriteOutcome)).IsEqualTo(
            (ModuleFailure.OutcomeUnknown, (WriteOutcome?)null, ModuleFailure.Unavailable, (WriteOutcome?)null));
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    [MethodDataSource(nameof(RefusalsThatStateNoOutcome))]
    public async Task Write_RefusalThatStatesNotCommittedWhereTheContractDoesNotLetIt_CarriesNoOutcome(string operation, int status,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.HostOf(operation).Answer(status, Stating("NotCommitted"));
        await using var index = new ConnectedIndex(host);

        // Act
        ModuleOperationFailure? failure = await FailureAsync(() => DossierWire.CallAsync(index, operation, cancellationToken));

        // Assert
        await Assert.That((failure is null, failure?.WriteOutcome)).IsEqualTo((false, (WriteOutcome?)null));
    }

    [Test]
    [EpicRequirement("REQ-C02")]
    public async Task CreateFolderAsync_UnavailableThatStatesNotCommitted_PassesTheStatedOutcomeOn(CancellationToken cancellationToken)
    {
        // Arrange
        _host.Answer(503, Stating("NotCommitted"));
        await using ConnectedIndex index = Sut;

        // Act
        ModuleOperationFailure? failure = await FailureAsync(
            () => index.Catalogs.CreateFolderAsync(s_workspace, "research", "Sources", cancellationToken));

        // Assert
        await Assert.That((failure?.Failure, failure?.WriteOutcome)).IsEqualTo((ModuleFailure.Unavailable, (WriteOutcome?)WriteOutcome.NotCommitted));
    }

    /// <summary>
    /// A value that the contract does not name states nothing, so a failed write stays of unknown outcome.
    /// </summary>
    /// <param name="stated">What the answer holds as its outcome.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C05")]
    [Arguments("Unknown")]
    [Arguments("notcommitted")]
    [Arguments("Committed")]
    public async Task UploadAsync_UnavailableThatStatesNoOutcomeOfTheContract_LeavesTheOutcomeUnknown(string stated, CancellationToken cancellationToken)
    {
        // Arrange
        _host.Answer(503, Stating(stated));
        await using ConnectedIndex index = Sut;

        // Act
        ModuleOperationFailure? failure = await FailureAsync(() => index.Documents.UploadAsync(Upload(), cancellationToken));

        // Assert
        await Assert.That((failure?.Failure, failure?.WriteOutcome)).IsEqualTo((ModuleFailure.OutcomeUnknown, (WriteOutcome?)null));
    }

    /// <summary>
    /// A read stores nothing, so its failure states no outcome, whatever the answer holds.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C02")]
    public async Task SourcesAsync_UnavailableThatStatesAnOutcome_StatesNoneForARead(CancellationToken cancellationToken)
    {
        // Arrange
        // A read is sent once more after this status, so the answer is scripted twice.
        _host.Answer(503, Stating("NotCommitted")).Answer(503, Stating("NotCommitted"));
        await using ConnectedIndex index = Sut;

        // Act
        ModuleOperationFailure? failure = await FailureAsync(() => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken));

        // Assert
        await Assert.That((failure?.Failure, failure?.WriteOutcome)).IsEqualTo((ModuleFailure.Unavailable, (WriteOutcome?)null));
    }

    /// <summary>
    /// Lists each write with the statuses that refuse it and with which the contract lets a host state no outcome: a
    /// 404 and a 409 count for an upload alone.
    /// </summary>
    /// <returns>The name of the operation and the status.</returns>
    public static IEnumerable<(string Operation, int Status)> RefusalsThatStateNoOutcome()
    {
        string[] uploads = [IndexContractOperations.Upload, IndexContractOperations.UploadDossierSource];
        string[] others = [IndexContractOperations.CreateIndex, IndexContractOperations.CreateFolder, IndexContractOperations.SaveDossier,
            IndexContractOperations.AdmitDocument];
        int[] always = [400, 403, 413, 418, 422];
        return uploads.SelectMany(operation => always.Select(status => (operation, status)))
            .Concat(others.SelectMany(operation => always.Concat([404, 409]).Select(status => (operation, status))));
    }

    private static string Stating(string outcome) =>
        $$"""{"code":"MOD101","failure":"Unavailable","message":"Epic could not access or update the Index database.","writeOutcome":"{{outcome}}"}""";

    // What the Index module makes of the failure of a call, as every surface over the Index operations reports it.
    private static async Task<ModuleOperationFailure?> FailureAsync(Func<Task> call)
    {
        try
        {
            await call();
            return null;
        }
        catch (Exception failure) when (IndexFailures.Classify(failure) is { } classified)
        {
            return classified;
        }
    }

    private static UploadCommand Upload() =>
        new(s_upload, new(s_workspace, "research"), s_folder, "evidence.md", null, "Evidence", null, "# Evidence");
}
