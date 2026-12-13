using Epic.Index;
using Epic.Index.Data.Remote.Api;
using Epic.Index.Domain;
using Epic.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, how local Epic learns what a host offers: when it asks, how long it keeps the
/// answer, and that an operation the host does not state is refused before anything of it is sent.
/// </summary>
public sealed class RemoteIndexContractTests
{
    private const string NotOffered =
        "This Index operation is not available for connected indexes yet. The host that this installation is connected to does not offer it.";

    [Test]
    [EpicRequirement("REQ-C06")]
    public async Task Operation_HostStatesIt_AsksOnceAndKeepsTheAnswer(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(DossierWire.Draft)).Answer(200, DossierWire.Json(DossierWire.Draft));
        await using var index = new ConnectedIndex(host);

        // Act
        await index.Dossiers.EditDossierAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier, cancellationToken);
        await index.Dossiers.EditDossierAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier, cancellationToken);

        // Assert
        string draft = $"{DossierWire.IndexAddress}/dossiers/{DossierWire.Dossier:D}/draft";
        await Assert.That(Addresses(host)).IsEquivalentTo([DossierWire.ContractAddress, draft, draft]);
    }

    [Test]
    [EpicRequirement("REQ-C06")]
    public async Task Operation_AnswerKeptForItsWholeTime_AsksAgainWhatTheHostOffers(CancellationToken cancellationToken)
    {
        // Arrange
        var clock = new FakeTimeProvider();
        ScriptedHost host = DossierWire.Host(IndexContractOperations.FirstSlice)
            .Answer(200, DossierWire.Json(new IndexContract(1, IndexContractOperations.All))).Answer(200, DossierWire.Json(DossierWire.Draft));
        await using var index = new ConnectedIndex(host, clock: clock);
        Task<DossierDraft> ReadAsync() => index.Dossiers.EditDossierAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier, cancellationToken);
        Func<Task> refused = () => ReadAsync();
        await Assert.That(refused).ThrowsExactly<IndexRuleException>();
        clock.Advance(IndexApi.ContractKeptFor - TimeSpan.FromTicks(1));
        await Assert.That(refused).ThrowsExactly<IndexRuleException>();
        int askedWhileKept = host.Requests.Count;
        clock.Advance(TimeSpan.FromTicks(1));

        // Act
        DossierDraft read = await ReadAsync();

        // Assert
        await Assert.That((askedWhileKept, host.Requests.Count, read.DossierId)).IsEqualTo((1, 3, DossierWire.Dossier));
    }

    [Test]
    [EpicRequirement("REQ-C06")]
    [MethodDataSource(typeof(DossierWire), nameof(DossierWire.Operations))]
    public async Task Operation_HostDoesNotStateIt_IsRefusedAndOnlyTheQuestionIsSent(string operation, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host([.. IndexContractOperations.All.Where(name => name != operation), "aNameFromLater"]);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        IndexRuleException failure = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(failure.Message).IsEqualTo(NotOffered);
        await Assert.That(Addresses(host)).IsEquivalentTo([DossierWire.ContractAddress]);
    }

    [Test]
    [EpicRequirement("REQ-C06")]
    [MethodDataSource(typeof(DossierWire), nameof(DossierWire.Operations))]
    public async Task Operation_HostWithoutAContractAnswer_IsTakenAsAHostOfTheFirstSix(string operation, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(404);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        IndexRuleException failure = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((failure.Message, host.Requests.Count)).IsEqualTo((NotOffered, 1));
    }

    /// <summary>
    /// A newer contract can have another form than the one that this build reads. The version alone says that, and the
    /// answer is kept: the next operation is refused without asking the host again.
    /// </summary>
    /// <param name="contract">What the host states.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C06")]
    [Arguments("""{"version":2,"operations":["readDossier"]}""")]
    [Arguments("""{"version":2,"operations":{"readDossier":{"since":1}}}""")]
    [Arguments("""{"version":2,"operations":[{"name":"readDossier"}]}""")]
    [Arguments("""{"version":3,"operations":null}""")]
    [Arguments("""{"version":3}""")]
    public async Task Operation_HostSpeaksANewerContract_IsRefusedWithTheAdviceToUpdate(string contract, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, contract);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, IndexContractOperations.ReadDossier, cancellationToken);

        // Assert
        IndexRuleException first = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        IndexRuleException second = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        const string Advice = "This Index operation is not available for connected indexes yet. "
            + "The host speaks a newer version of the Index API than this local Epic reads: update local Epic.";
        await Assert.That((first.Message, second.Message, host.Requests.Count)).IsEqualTo((Advice, Advice, 1));
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(200, "{}", "application/json")]
    [Arguments(200, """{"operations":["readDossier"]}""", "application/json")]
    [Arguments(200, """{"version":0,"operations":[]}""", "application/json")]
    [Arguments(200, """{"version":"two","operations":["readDossier"]}""", "application/json")]
    [Arguments(200, """{"version":1,"operations":null}""", "application/json")]
    [Arguments(200, """{"version":1,"operations":"listDossiers"}""", "application/json")]
    [Arguments(200, """{"version":1,"operations":[null,"readDossier"]}""", "application/json")]
    [Arguments(200, """{"version":1,"operations":["readDossier",7]}""", "application/json")]
    [Arguments(200, "<html></html>", "text/html")]
    [Arguments(500, null, "application/json")]
    public async Task Operation_AnswerAboutTheContractIsUnusable_IsUnavailableAndTheNextCallAsksAgain(int status, string? body, string mediaType,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(status, body, mediaType)
            .Answer(200, DossierWire.Json(new IndexContract(1, IndexContractOperations.All))).Answer(200, DossierWire.Json(DossierWire.Read));
        await using var index = new ConnectedIndex(host);
        Func<Task> act = () => DossierWire.CallAsync(index, IndexContractOperations.ReadDossier, cancellationToken);
        await Assert.That(act).ThrowsExactly<IndexStorageException>();

        // Act
        await act();

        // Assert
        await Assert.That(Addresses(host)).IsEquivalentTo([DossierWire.ContractAddress, DossierWire.ContractAddress,
            $"{DossierWire.IndexAddress}/dossiers/{DossierWire.Dossier:D}"]);
    }

    /// <summary>
    /// A list with a null in it is malformed, also when it names the operation. Nothing of a write is sent on it, and
    /// it is not kept: the next save asks the host again.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task SaveDossierAsync_ContractWithANullBetweenItsNames_SendsNoSaveAndIsNotKept(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, """{"version":1,"operations":["saveDossier",null]}""")
            .Answer(200, DossierWire.Json(new IndexContract(1, IndexContractOperations.All))).Answer(200, DossierWire.Json(DossierWire.Entry));
        await using var index = new ConnectedIndex(host);
        Func<Task> act = () => DossierWire.CallAsync(index, IndexContractOperations.SaveDossier, cancellationToken);

        // Act
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await act();

        // Assert
        await Assert.That(failure.Message).IsEqualTo("The host gave an answer that local Epic cannot use.");
        await Assert.That(Addresses(host)).IsEquivalentTo([DossierWire.ContractAddress, DossierWire.ContractAddress,
            $"{DossierWire.IndexAddress}/dossiers/{DossierWire.Dossier:D}/revisions/{DossierWire.Revision:D}"]);
    }

    [Test]
    [EpicRequirement("REQ-C06")]
    public async Task Operation_OfTheFirstSix_IsSentWithoutAskingWhatTheHostOffers(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, """{"workspaces":[],"indexes":[]}""")
            .Answer(200, "# Evidence", "text/markdown; charset=utf-8");
        await using var index = new ConnectedIndex(host);

        // Act
        await index.Catalogs.CatalogAsync(cancellationToken);
        await index.Documents.ReadMarkdownAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Document, cancellationToken);

        // Assert
        await Assert.That(Addresses(host)).DoesNotContain(DossierWire.ContractAddress);
    }

    private static IEnumerable<string> Addresses(ScriptedHost host) => host.Requests.Select(static request => request.Address.AbsoluteUri);
}
