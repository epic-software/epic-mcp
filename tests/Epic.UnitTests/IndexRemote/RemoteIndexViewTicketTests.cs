using System.Text.Json;
using Epic.Index;
using Epic.Index.Data.Remote.Api;
using Epic.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, how local Epic asks a host for a view ticket: only a host that states the
/// operation is asked, and only a ticket of the agreed form and lifetime is used. The ticket is a secret, so no
/// failure names it.
/// </summary>
public sealed class RemoteIndexViewTicketTests
{
    private const string Ticket = "view-ticket_0123456789abcdefghij";
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_inAnHour = s_now.AddHours(1);

    /// <summary>
    /// A host that states the operation issues a ticket, and local Epic gives it with its expiry as the host stated them.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task IssueAsync_HostThatStatesIt_GivesTheTicketWithItsExpiry(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, Answer(Ticket, s_inAnHour));
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        IndexViewTicket? actual = await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        await Assert.That((actual?.Ticket, actual?.ExpiresAt)).IsEqualTo((Ticket, s_inAnHour));
    }

    /// <summary>
    /// The request is a POST without a body to the address of the contract, with the bearer of the person like every
    /// request of the Index API.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task IssueAsync_HostThatStatesIt_SendsAPostWithoutABodyAndWithTheBearer(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, Answer(Ticket, s_inAnHour));
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        ReceivedRequest sent = host.Requests[^1];
        await Assert.That((sent.Method, sent.Address.ToString(), sent.Scheme, sent.Token, sent.Body))
            .IsEqualTo(("POST", "https://epic.test/api/index/view-tickets", "Bearer", ConnectedIndex.Token, (string?)null));
    }

    /// <summary>
    /// A host that does not state the operation is not asked for a ticket, and that is no failure: there is no ticket.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task IssueAsync_HostThatDoesNotStateIt_GivesNoTicketAndSendsOnlyTheQuestion(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host([.. IndexContractOperations.All.Where(name => name != IndexContractOperations.IssueViewTicket)]);
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        IndexViewTicket? actual = await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        await Assert.That((actual is null, host.Requests.Count, host.Requests[0].Address.AbsolutePath)).IsEqualTo((true, 1, "/api/index/contract"));
    }

    /// <summary>
    /// A host from before the answer about the contract offers the first six operations, so it issues no ticket.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task IssueAsync_HostWithoutAContractAnswer_GivesNoTicketAndSendsOnlyTheQuestion(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(404);
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        IndexViewTicket? actual = await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        await Assert.That((actual is null, host.Requests.Count)).IsEqualTo((true, 1));
    }

    /// <summary>
    /// A host of a newer contract may give the name another meaning, so it is not asked for a ticket either.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task IssueAsync_HostOfANewerContract_GivesNoTicketAndSendsOnlyTheQuestion(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, """{"version":2,"operations":["issueViewTicket"]}""");
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        IndexViewTicket? actual = await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        await Assert.That((actual is null, host.Requests.Count)).IsEqualTo((true, 1));
    }

    /// <summary>
    /// A ticket of the shortest and of the longest length, and one that stays valid for exactly a day, are used.
    /// </summary>
    /// <param name="length">The number of characters of the ticket.</param>
    /// <param name="minutes">The minutes from now until the ticket expires.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    [Arguments(16, 60)]
    [Arguments(512, 60)]
    [Arguments(32, 24 * 60)]
    public async Task IssueAsync_TicketAtTheBoundsOfItsLengthAndLifetime_IsUsed(int length, int minutes, CancellationToken cancellationToken)
    {
        // Arrange
        string ticket = new('A', length);
        ScriptedHost host = DossierWire.Host().Answer(200, Answer(ticket, s_now.AddMinutes(minutes)));
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        IndexViewTicket? actual = await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        await Assert.That(actual?.Ticket).IsEqualTo(ticket);
    }

    /// <summary>
    /// An answer that is no ticket of the agreed form and lifetime is not used: a ticket that is too short or too long,
    /// one with a character outside the base64url alphabet, one that has expired or expires now, one that stays valid
    /// longer than a day, one whose expiry is no moment or has no offset, which would be read as the local time of
    /// this PC, and an answer without one of its members.
    /// </summary>
    /// <param name="answer">The body of the answer.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    [Arguments("""{"ticket":"AAAAAAAAAAAAAAA","expiresAt":"2026-12-15T11:00:00+00:00"}""")]
    [Arguments("""{"ticket":"view-ticket_0123456789abcdefghij=","expiresAt":"2026-12-15T11:00:00+00:00"}""")]
    [Arguments("""{"ticket":"view+ticket/0123456789abcdefghij","expiresAt":"2026-12-15T11:00:00+00:00"}""")]
    [Arguments("""{"ticket":"view ticket 0123456789abcdefghij","expiresAt":"2026-12-15T11:00:00+00:00"}""")]
    [Arguments("""{"ticket":"view-ticket_0123456789abcdefghij","expiresAt":"2026-12-15T09:59:59+00:00"}""")]
    [Arguments("""{"ticket":"view-ticket_0123456789abcdefghij","expiresAt":"2026-12-15T10:00:00+00:00"}""")]
    [Arguments("""{"ticket":"view-ticket_0123456789abcdefghij","expiresAt":"2026-12-16T10:00:01+00:00"}""")]
    [Arguments("""{"ticket":"view-ticket_0123456789abcdefghij","expiresAt":"tomorrow"}""")]
    [Arguments("""{"ticket":"view-ticket_0123456789abcdefghij"}""")]
    [Arguments("""{"expiresAt":"2026-12-15T11:00:00+00:00"}""")]
    [Arguments("""{"ticket":7,"expiresAt":"2026-12-15T11:00:00+00:00"}""")]
    [Arguments("""{"ticket":"view-ticket_0123456789abcdefghij","expiresAt":"2026-12-15T11:00:00"}""")]
    [Arguments("""{"ticket":"view-ticket_0123456789abcdefghij","expiresAt":"2026-12-16T00:30:00"}""")]
    public async Task IssueAsync_AnswerThatIsNoUsableTicket_IsUnavailable(string answer, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, answer);
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        Func<Task> act = async () => await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    /// <summary>
    /// A ticket that is longer than a ticket may be is not used either.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task IssueAsync_TicketLongerThanTheLongest_IsUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, Answer(new string('A', IndexApi.LongestViewTicket + 1), s_inAnHour));
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        Func<Task> act = async () => await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    /// <summary>
    /// A host that hands back the access token of the request as the ticket gives the person's credential to the page.
    /// The answer is not used.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task IssueAsync_TicketThatRepeatsTheAccessToken_IsNotUsed(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, Answer(ConnectedIndex.Token, s_inAnHour));
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        Func<Task> act = async () => await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.InnerException?.Message).IsEqualTo("The answer of the host repeated the access token and was left out.");
    }

    /// <summary>
    /// The failure for a ticket that is not used names no part of the ticket, in its message or in its causes.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task IssueAsync_ExpiredTicket_FailsWithoutNamingTheTicket(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, Answer(Ticket, s_now.AddSeconds(-1)));
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        Func<Task> act = async () => await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.ToString()).DoesNotContain(Ticket);
    }

    /// <summary>
    /// A refusal of the host is told in words of local Epic, as for every operation beyond the first slice, and never
    /// in the words of the host, which here name the ticket.
    /// </summary>
    /// <param name="status">The status of the refusal.</param>
    /// <param name="expected">The type of the failure.</param>
    /// <param name="message">The message of the failure.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    [Arguments(403, typeof(IndexAccessDeniedException), "The host refused this operation for the signed-in person.")]
    [Arguments(404, typeof(IndexNotFoundException), "The host does not issue view tickets.")]
    [Arguments(500, typeof(IndexStorageException), "The host answered with status 500, which local Epic cannot use.")]
    public async Task IssueAsync_HostRefuses_FailsInWordsOfLocalEpic(int status, Type expected, string message, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(status, """{"message":"Ticket view-ticket_0123456789abcdefghij was refused."}""");
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        Func<Task> act = async () => await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That((failure.GetType(), failure.Message)).IsEqualTo((expected, message));
    }

    /// <summary>
    /// A host that is unavailable gives no ticket: the caller learns that the storage failed.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task IssueAsync_HostThatIsUnavailable_FailsAsAStorageFailure(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(503).Answer(200, Answer(Ticket, s_inAnHour));
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        Func<Task> act = async () => await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    /// <summary>
    /// The host makes a ticket for every request, so a request that failed is not sent again by itself.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task IssueAsync_HostThatIsUnavailable_IsAskedOnce(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(503).Answer(200, Answer(Ticket, s_inAnHour));
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider(s_now));

        // Act
        try
        {
            await index.ViewAccess.IssueAsync(cancellationToken);
        }
        catch (IndexStorageException)
        {
            // The failure is the subject of the test before.
        }

        // Assert
        await Assert.That(host.AnswersLeft).IsEqualTo(1);
    }

    /// <summary>
    /// Without a sign-in nothing can be asked, and the caller learns that the person is not signed in.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task IssueAsync_NoSignIn_IsDenied(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, Answer(Ticket, s_inAnHour));
        await using var index = new ConnectedIndex(host, new FixedHostTokens(null), clock: new FakeTimeProvider(s_now));

        // Act
        Func<Task> act = async () => await index.ViewAccess.IssueAsync(cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexAccessDeniedException>();
    }

    /// <summary>
    /// The text form of a ticket is the name of its type and names no part of it, so a ticket that reaches a log by
    /// mistake gives nothing away.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task ToString_Ticket_DoesNotNameTheTicket()
    {
        // Arrange
        var sut = new IndexViewTicket(Ticket, s_inAnHour);

        // Act
        string? actual = sut.ToString();

        // Assert
        await Assert.That(actual).IsEqualTo("Epic.Index.IndexViewTicket");
    }

    private static string Answer(string ticket, DateTimeOffset expiresAt) => JsonSerializer.Serialize(new { ticket, expiresAt });
}
