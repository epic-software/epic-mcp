using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Requests;
using Epic.Testing;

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
    /// An operation that reads nothing back and writes nothing was still applied, so its request is recorded.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_AnOperationThatWritesNothing_IsRecorded()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);

        // Act
        DesignerRequestWrite<DomainModel> result = await app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace,
            token => app.Definitions.ReadDomainAsync(s_workspace, domain, token), _ => new([], "Nothing changed."), Cancellation);

        // Assert
        await Assert.That(result).IsTypeOf<DesignerRequestWrite<DomainModel>.Committed>();
        await Assert.That(app.Rows().Length).IsEqualTo(1);
    }

    /// <summary>
    /// The second write of an operation starts from what the first one saved, as it would in a unit of its own.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RunAsync_AnOperationWithTwoWrites_CommitsBoth()
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);

        // Act
        await app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace, async token =>
        {
            ConceptDetail order = await app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Order"), token);
            return await app.Definitions.SaveConceptAsync(s_workspace, domain, order.Id, Concept("Purchase") with { ExpectedVersion = order.Version },
                token);
        }, Made, Cancellation);

        // Assert
        await Assert.That(await ConceptNamesAsync(app, domain)).IsEquivalentTo(["Purchase"], CollectionOrdering.Matching);
        await Assert.That(app.Rows().Length).IsEqualTo(1);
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
    /// After a request, applied or refused, a service call runs in a unit of its own as it did before: it commits by
    /// itself and adds no row of a request.
    /// </summary>
    /// <param name="refused">Whether the request before the call was refused.</param>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [EpicRequirement("designer-typed-requests")]
    public async Task ServiceCall_AfterARequest_CommitsOnItsOwnWithoutARow(bool refused)
    {
        // Arrange
        await using DesignerRequestFixture app = await DesignerRequestFixture.CreateAsync(Cancellation);
        string domain = await DomainAsync(app);
        try
        {
            await app.Requests.RunAsync(Request(domain), RequestBudget.None, s_workspace,
                token => app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept(refused ? " " : "Order"), token), Made, Cancellation);
        }
        catch (DesignerValidationException) when (refused)
        {
            // The refused request is the arrangement.
        }

        // Act
        ConceptDetail customer = await app.Definitions.SaveConceptAsync(s_workspace, domain, null, Concept("Customer"), Cancellation);

        // Assert
        await Assert.That(customer.Name).IsEqualTo("Customer");
        await Assert.That((await ConceptNamesAsync(app, domain)).Contains("Customer")).IsTrue();
        await Assert.That(app.Rows().Length).IsEqualTo(refused ? 0 : 1);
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
}
