using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Sql;
using Epic.Designer.Requests;
using Epic.Infra.Sqlite;
using Epic.Requests;
using Epic.Testing;
using Microsoft.EntityFrameworkCore;
using DomainModel = Epic.Designer.Domain.Domain;

namespace Epic.ContractTests.Requests;

/// <summary>
/// Checks that one operation of a Designer service runs as a typed request: its writes and the row of the request in one
/// commit, and a repeat answered from that row.
/// </summary>
public sealed class DesignerRequestStoreTests
{
    private const string Type = "designer.concept.save";
    private const string Asker = "person@example.com";
    private static readonly Guid s_requestId = new("60000000-0000-0000-0000-000000000002");
    private static readonly Guid s_otherRequestId = new("60000000-0000-0000-0000-000000000003");
    private static readonly Guid s_unregistered = new("60000000-0000-0000-0000-000000000009");
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);
    private static readonly Guid s_workspace = DesignerRequestFixture.Workspace;

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_ANewRequest_CommitsTheChangeWithOneRowOfTheRequest()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        int draws = 0;

        // Act
        DesignerRequestWrite<ConceptDetail> result = await app.Requests.RunAsync(Request(domain), new(() => draws++), s_workspace,
            token => app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token), Made, Cancellation);

        // Assert
        var committed = (DesignerRequestWrite<ConceptDetail>.Committed)result;
        await Assert.That(committed.Repeated).IsFalse();
        await Assert.That(committed.Value!.Name).IsEqualTo("Order");
        await Assert.That(committed.Made.ToJson()).IsEqualTo(Made(committed.Value).ToJson());
        await Assert.That(draws).IsEqualTo(1);
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEquivalentTo(["Order"], CollectionOrdering.Matching);
        await Assert.That(app.Rows()).IsEquivalentTo([(Type, Target(domain), "model_tool", (string?)Asker, "fingerprint-1")],
            CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_TheSameRequestAgain_AnswersTheKeptEffectsWithoutRunningTheOperation()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        var first = (DesignerRequestWrite<ConceptDetail>.Committed)await app.Requests.RunAsync(Request(domain), RequestBudget.None,
            s_workspace, token => app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token), Made, Cancellation);
        int runs = 0;
        int draws = 0;

        // Act
        DesignerRequestWrite<ConceptDetail> result = await app.Requests.RunAsync(Request(domain), new(() => draws++), s_workspace,
            token =>
            {
                runs++;
                return app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Customer"), token);
            }, Made, Cancellation);

        // Assert
        var repeat = (DesignerRequestWrite<ConceptDetail>.Committed)result;
        await Assert.That(repeat.Repeated).IsTrue();
        await Assert.That(repeat.Value).IsNull();
        await Assert.That(repeat.Made.ToJson()).IsEqualTo(first.Made.ToJson());
        await Assert.That((runs, draws)).IsEqualTo((0, 0));
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEquivalentTo(["Order"], CollectionOrdering.Matching);
        await Assert.That(app.Rows().Length).IsEqualTo(1);
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_TheSameIdWithAnotherFingerprint_IsReusedAndChangesNothing()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        await app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace,
            token => app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token), Made, Cancellation);
        int runs = 0;

        // Act
        DesignerRequestWrite<ConceptDetail> result = await app.Requests.RunAsync(Request(domain) with { Fingerprint = "fingerprint-2" },
            RequestBudget.None, s_workspace, token =>
            {
                runs++;
                return app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Customer"), token);
            }, Made, Cancellation);

        // Assert
        await Assert.That(result).IsTypeOf<DesignerRequestWrite<ConceptDetail>.Reused>();
        await Assert.That(runs).IsEqualTo(0);
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEquivalentTo(["Order"], CollectionOrdering.Matching);
        await Assert.That(app.Rows().Length).IsEqualTo(1);
    }

    /// <summary>
    /// After the operator narrows the limit, the workspace is not found for a repeat and for a reused ID as it is for a
    /// new request, so a caller learns nothing about the IDs that were used there.
    /// </summary>
    /// <param name="fingerprint">The fingerprint of the second send: the same for a repeat, another for a reused ID.</param>
    [Test]
    [Arguments("fingerprint-1")]
    [Arguments("fingerprint-2")]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_AnIdUsedInAWorkspaceThatIsNoLongerServed_IsNotFound(string fingerprint)
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        await app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace,
            token => app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token), Made, Cancellation);
        app.StopServing();
        int runs = 0;

        // Act
        Func<Task> act = () => app.Requests.RunAsync(Request(domain) with { Fingerprint = fingerprint }, RequestBudget.None, s_workspace,
            token =>
            {
                runs++;
                return app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Customer"), token);
            }, Made, Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerNotFoundException>().WithMessage("The workspace is unavailable.", StringComparison.Ordinal);
        await Assert.That(runs).IsEqualTo(0);
        await Assert.That(app.Rows().Length).IsEqualTo(1);
    }

    /// <summary>
    /// A kept receipt that cannot be read belongs to a request that is committed, so the failure says so and is not
    /// one of a storage that is away for a moment.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_ARepeatWhoseKeptReceiptCannotBeRead_ReportsTheDamagedReceipt()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        await app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace,
            token => app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token), Made, Cancellation);
        app.DamageReceipts();
        int runs = 0;

        // Act
        Func<Task> act = () => app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace, token =>
        {
            runs++;
            return app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Customer"), token);
        }, Made, Cancellation);

        // Assert
        DesignerStorageException? damaged = await Assert.That(act).ThrowsExactly<DesignerStorageException>()
            .WithMessage($"Request {s_requestId} is committed, but the receipt that is kept of it cannot be read.", StringComparison.Ordinal);
        await Assert.That((damaged!.ReceiptDamaged, damaged.OutcomeUnknown, damaged.InnerException is System.Text.Json.JsonException))
            .IsEqualTo((true, false, true));
        await Assert.That(runs).IsEqualTo(0);
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEquivalentTo(["Order"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// The refusal of a damaged receipt sends the caller to read what the request stored, and not to send it again.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task Refusal_OfADamagedReceipt_AsksToReadWhatTheRequestStored()
    {
        // Arrange
        var damaged = new DesignerStorageException("The receipt is damaged.", false) { ReceiptDamaged = true };

        // Act
        RequestResult.Refused refusal = DesignerRefusals.Of(damaged, new(ChecksVersion: false));

        // Assert
        await Assert.That((refusal.Code, refusal.Message, refusal.Outcome, refusal.Retry, refusal.Next, refusal.Cause))
            .IsEqualTo((RequestCode.StorageUnavailable, "The receipt is damaged.", RequestOutcome.Rejected, (RequestRetry?)RequestRetry.Refresh,
                (string?)"Read the workspace to see what the request stored. Send a new request only for what is missing there.",
                (Exception?)damaged));
    }

    /// <summary>
    /// A refusal of the service is an exception of the service, and the request is not applied.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_AnOperationThatTheServiceRefusesAsInvalid_RecordsNothing()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);

        // Act
        Func<Task> act = () => app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace,
            token => app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept(" "), token), Made, Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerValidationException>();
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEmpty();
        await Assert.That(app.Rows()).IsEmpty();
    }

    /// <summary>
    /// A version conflict after an earlier write of the same operation drops that write as well.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_AnOperationThatMeetsAVersionConflict_RecordsNothingAndDropsItsEarlierWrite()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        ConceptDetail order = await app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), Cancellation);

        // Act
        Func<Task> act = () => app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace, async token =>
        {
            await app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Customer"), token);
            return await app.Definitions.SaveConceptAsync(s_workspace, domain, order.Id, Concept("Purchase") with { ExpectedVersion = order.Version + 5 },
                token);
        }, Made, Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerConflictException>();
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEquivalentTo(["Order"], CollectionOrdering.Matching);
        await Assert.That(app.Rows()).IsEmpty();
    }

    /// <summary>
    /// A request whose receipt cannot be named drops what its operation wrote.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_WhenNamingWhatItMadeFails_KeepsNothing()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);

        // Act
        Func<Task> act = () => app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace,
            token => app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token),
            _ => throw new UnnamedEffect(), Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<UnnamedEffect>();
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEmpty();
        await Assert.That(app.Rows()).IsEmpty();
    }

    /// <summary>
    /// A budget that is spent drops what the operation wrote, after the operation ran.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_WithASpentBudget_KeepsNothing()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        int runs = 0;

        // Act
        Func<Task> act = () => app.Requests.RunAsync(Request(domain), new(static () => throw new SpentBudget()), s_workspace, token =>
        {
            runs++;
            return app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token);
        }, Made, Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<SpentBudget>();
        await Assert.That(runs).IsEqualTo(1);
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEmpty();
        await Assert.That(app.Rows()).IsEmpty();
    }

    /// <summary>
    /// An operation that goes on after one of its saves failed does not commit what its other writes left: the failure
    /// of the save ends the request.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_AnOperationThatIgnoresAFailedSave_KeepsNothing()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        IDesignerStore<IDesignerDefinitionReader, IDesignerDefinitionWriter> store = app.DefinitionStore;

        // Act
        Func<Task> act = () => app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace, async token =>
        {
            ConceptDetail order = await app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token);
            // A domain in a workspace that the database does not know breaks a foreign key when it is saved.
            Task<int> failed = store.WriteAsync(s_workspace, async writer =>
            {
                await writer.SaveAsync(DomainModel.Create(s_unregistered, "Stray", "Belongs nowhere.", null, null, null, "Draft"), token);
                return 0;
            }, token);
            await Task.WhenAny(failed);
            return order;
        }, Made, Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerStorageException>();
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEmpty();
        await Assert.That(app.Rows()).IsEmpty();
    }

    /// <summary>
    /// The context of a request serves one store call at a time, so a second call that starts while one runs is
    /// refused, and the request keeps nothing.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_TwoStoreCallsAtOnceInOneOperation_RefusesTheSecondAndKeepsNothing()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        IDesignerStore<IDesignerDefinitionReader, IDesignerDefinitionWriter> store = app.DefinitionStore;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        Func<Task> act = () => app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace, async token =>
        {
            await app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token);
            Task<int> first = store.ReadAsync(s_workspace, async _ =>
            {
                entered.SetResult();
                await release.Task.WaitAsync(s_wait, token);
                return 1;
            }, token);
            await entered.Task.WaitAsync(s_wait, token);
            Task<int> second = store.ReadAsync(s_workspace, static _ => Task.FromResult(2), token);
            release.SetResult();
            return (await Task.WhenAll(first, second)).Sum();
        }, _ => new([], "Read twice."), Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>().WithMessage("A Designer request runs one store call at a time.",
            StringComparison.Ordinal);
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEmpty();
        await Assert.That(app.Rows()).IsEmpty();
    }

    /// <summary>
    /// A request inside the operation of another would wait for the writer lock that the other holds, so it is refused,
    /// and neither keeps anything.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_InsideTheOperationOfAnotherRequest_IsRefusedAndKeepsNothing()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);

        // Act
        Func<Task> act = () => Task.Run(() => app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace, async token =>
        {
            await app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token);
            return await app.Requests.RunAsync(Request(domain) with { RequestId = s_otherRequestId }, RequestBudget.None, s_workspace,
                inner => app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Customer"), inner), Made, token);
        }, _ => new([], "Nested."), Cancellation), Cancellation).WaitAsync(s_wait, Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>().WithMessage(
            "A Designer request cannot run inside the operation of another.", StringComparison.Ordinal);
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEmpty();
        await Assert.That(app.Rows()).IsEmpty();
    }

    /// <summary>
    /// A request that is cancelled while its operation runs keeps nothing of what the operation wrote before.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_CancelledWhileItsOperationRuns_KeepsNothing()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        using var stop = new CancellationTokenSource();

        // Act
        Func<Task> act = () => app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace, async token =>
        {
            await app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token);
            await stop.CancelAsync();
            return await app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Customer"), token);
        }, Made, stop.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEmpty();
        await Assert.That(app.Rows()).IsEmpty();
    }

    /// <summary>
    /// Two requests in flows of their own each commit their own write with their own row: the second waits for the
    /// first and does not join it.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_TwoRequestsInParallelFlows_CommitEachOnItsOwn()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DesignerRequestWrite<ConceptDetail>> first = Task.Run(() => app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace,
            async token =>
            {
                ConceptDetail order = await app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token);
                written.SetResult();
                await release.Task.WaitAsync(s_wait, token);
                return order;
            }, Made, Cancellation), Cancellation);
        await written.Task.WaitAsync(s_wait, Cancellation);

        // Act
        Task<DesignerRequestWrite<ConceptDetail>> second = Task.Run(() => app.Requests.RunAsync(Request(domain) with { RequestId = s_otherRequestId },
            RequestBudget.None, s_workspace, token => app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Customer"), token), Made,
            Cancellation), Cancellation);
        release.SetResult();
        DesignerRequestWrite<ConceptDetail>[] results = await Task.WhenAll(first, second).WaitAsync(s_wait, Cancellation);

        // Assert
        await Assert.That(results.Select(result => ((DesignerRequestWrite<ConceptDetail>.Committed)result).Value!.Name))
            .IsEquivalentTo(["Order", "Customer"], CollectionOrdering.Matching);
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEquivalentTo(["Customer", "Order"], CollectionOrdering.Matching);
        await Assert.That(app.Receipts().Select(row => row.RequestId))
            .IsEquivalentTo([s_requestId.ToString("D").ToUpperInvariant(), s_otherRequestId.ToString("D").ToUpperInvariant()], CollectionOrdering.Matching);
    }

    /// <summary>
    /// An operation that reads nothing back and writes nothing was still applied, so its request is recorded, with the
    /// receipt that names what it made.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_AnOperationThatWritesNothing_IsRecorded()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        var nothing = new RequestMade([], "Nothing changed.");

        // Act
        DesignerRequestWrite<int> result = await app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace,
            async token => (await app.Definitions.ReadDomainAsync(s_workspace, domain, token)).Concepts.Length, _ => nothing, Cancellation);

        // Assert
        await Assert.That(result).IsTypeOf<DesignerRequestWrite<int>.Committed>();
        await Assert.That(app.Rows()).IsEquivalentTo([(Type, Target(domain), "model_tool", (string?)Asker, "fingerprint-1")],
            CollectionOrdering.Matching);
        await Assert.That(app.Receipts()).IsEquivalentTo(
            [(s_requestId.ToString("D").ToUpperInvariant(), s_workspace.ToString("D").ToUpperInvariant(), nothing.ToJson())], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Inside the request the operation reads its own write. Outside it, in a flow of its own and on another
    /// connection, nothing of the request shows before the commit.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_AnOperationThatReadsWritesAndReadsAgain_SeesItsOwnWriteAndCommitsOnce()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DesignerRequestWrite<(int Before, int After)>> run = Task.Run(() => app.Requests.RunAsync(Request(domain), RequestBudget.None,
            s_workspace, async token =>
            {
                int before = (await app.Definitions.ReadDomainAsync(s_workspace, domain, token)).Concepts.Length;
                await app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token);
                int after = (await app.Definitions.ReadDomainAsync(s_workspace, domain, token)).Concepts.Length;
                written.SetResult();
                await release.Task.WaitAsync(s_wait, token);
                return (before, after);
            }, _ => new([], "Order made."), Cancellation), Cancellation);
        await written.Task.WaitAsync(s_wait, Cancellation);
        (string[] Concepts, int Rows) outside = (await ConceptNamesAsync(app, domain), app.Rows().Length);

        // Act
        release.SetResult();
        DesignerRequestWrite<(int Before, int After)> result = await run.WaitAsync(s_wait, Cancellation);

        // Assert
        await Assert.That(((DesignerRequestWrite<(int Before, int After)>.Committed)result).Value).IsEqualTo((0, 1));
        await Assert.That(outside.Concepts).IsEmpty();
        await Assert.That(outside.Rows).IsEqualTo(0);
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEquivalentTo(["Order"], CollectionOrdering.Matching);
        await Assert.That(app.Rows().Length).IsEqualTo(1);
    }

    /// <summary>
    /// A service call that a flow outside the request makes while the request is open does not join it: it waits for
    /// the request, and when the request fails, the call still commits on its own, without a row of a request.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task ServiceCall_FromOutsideWhileARequestIsOpen_DoesNotJoinIt()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<CancellationToken, Task<ConceptDetail>> failing = async token =>
        {
            await app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token);
            written.SetResult();
            await release.Task.WaitAsync(s_wait, token);
            throw new StoppedOperation();
        };
        Task<DesignerRequestWrite<ConceptDetail>> run = Task.Run(() => app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace,
            failing, Made, Cancellation), Cancellation);
        await written.Task.WaitAsync(s_wait, Cancellation);
        Task asked = app.NextLookupAsync();

        // Act
        Task<ConceptDetail> outside = Task.Run(() => app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Customer"), Cancellation),
            Cancellation);
        await asked.WaitAsync(s_wait, Cancellation);
        release.SetResult();
        ConceptDetail customer = await outside.WaitAsync(s_wait, Cancellation);

        // Assert
        await Assert.That(() => run.WaitAsync(s_wait, Cancellation)).ThrowsExactly<StoppedOperation>();
        await Assert.That(customer.Name).IsEqualTo("Customer");
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEquivalentTo(["Customer"], CollectionOrdering.Matching);
        await Assert.That(app.Rows()).IsEmpty();
    }

    /// <summary>
    /// Startup requires the migration of the record of requests, which typed requests of Designer write, also when every
    /// mapped column is there.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task VerifySchema_RequestMigrationMissingFromHistory_RefusesDesignerStartup(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "designer-requests.db");
        await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);
        await DesignerPersistence.VerifySchemaAsync(path, null, cancellationToken);
        await using (EpicDbContext database = EpicDbContextFactory.Create(path))
        {
            string migration = database.Database.GetMigrations().Single(id => id.EndsWith("_RecordRequests", StringComparison.Ordinal));
            await database.Database.ExecuteSqlAsync($"DELETE FROM __EFMigrationsHistory WHERE MigrationId = {migration}", cancellationToken);
        }

        // Act
        Func<Task> act = () => DesignerPersistence.VerifySchemaAsync(path, null, cancellationToken).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<SqliteSchemaException>();
    }

    private static RequestEntry Request(string domain) =>
        new(s_requestId, Type, 1, "fingerprint-1", Target(domain), new(RequestDoor.ModelTool, Asker), false);

    private static string Target(string domain) => $"epic://designer/{s_workspace:D}/domains/{domain}";

    private static RequestMade Made(ConceptDetail concept) =>
        new([new("created", $"epic://designer/{s_workspace:D}/domains/{concept.DomainId}/concepts/{concept.Id}")], "Concept saved.");

    private static ConceptInput Concept(string name) => new(name, "A thing of the model.", null, null, "Draft");

    private static async Task<string> DomainAsync(DesignerRequestFixture app) =>
        (await app.Definitions.SaveDomainAsync(s_workspace, null, new("Orders", "Take orders.", null, null, null, "Draft"), Cancellation)).Id;

    private static async Task<string[]> ConceptNamesAsync(DesignerRequestFixture app, string domain) =>
        (await app.Definitions.ReadDomainAsync(s_workspace, domain, Cancellation)).Concepts.Select(concept => concept.Name).Order(StringComparer.Ordinal)
            .ToArray();

    private sealed class UnnamedEffect : Exception;

    private sealed class SpentBudget : Exception;

    private sealed class StoppedOperation : Exception;
}
