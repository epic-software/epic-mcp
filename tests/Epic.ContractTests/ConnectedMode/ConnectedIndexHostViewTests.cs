using System.Text.Json;
using System.Threading.RateLimiting;
using Epic.Index;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Launch;
using Epic.Testing;
using Epic.UnitTests;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Verifies what the Index module of a connected installation gives the launch of its view: the origin of the host with
/// a view ticket that the host issued, or nothing when the host cannot give one.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedIndexHostViewTests : IDisposable
{
    private const string Ticket = "view-ticket_0123456789abcdefghij";
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// A host that issues tickets gives one, and the access names the origin of the host, which the resource of the
    /// app declares, with that ticket.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenAsync_HostThatIssuesTickets_GivesTheOriginOfTheHostWithTheIssuedTicket(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(IndexContractOperations.All, cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        AppHostAccess? actual = await Sut(server).OpenAsync(cancellationToken);

        // Assert
        string issued = host.Exchanges[^1].Answer["body"]!["ticket"]!.GetValue<string>();
        await Assert.That((actual?.Origin, actual?.Ticket)).IsEqualTo(("https://epic.test", issued));
    }

    /// <summary>
    /// A host that does not state the operation is not asked for a ticket, and the launch gets no access.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenAsync_HostThatDoesNotStateIt_GivesNoAccessAndAsksForNoTicket(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync([.. IndexContractOperations.All.Where(name => name != IndexContractOperations.IssueViewTicket)],
            cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        AppHostAccess? actual = await Sut(server).OpenAsync(cancellationToken);

        // Assert
        await Assert.That((actual is null, string.Join(' ', host.Exchanges.Select(exchange => exchange.Request["path"]!.GetValue<string>()))))
            .IsEqualTo((true, "/api/index/contract"));
    }

    /// <summary>
    /// A caller whom the installation does not allow to read Index gets no access, and the host is sent nothing, not
    /// even the question what it offers.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenAsync_CallerWhoMayNotReadIndex_GivesNoAccessAndSendsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(IndexContractOperations.All, cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            authorization: new CapabilityAuthorization("workspace.read"));

        // Act
        AppHostAccess? actual = await Sut(server).OpenAsync(cancellationToken);

        // Assert
        await Assert.That((actual is null, host.Exchanges.Count)).IsEqualTo((true, 0));
    }

    /// <summary>
    /// The access draws on the budget of the reads as a read tool does: a caller whose budget is spent gets no access,
    /// and the host is sent nothing.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenAsync_CallerWhoseBudgetIsSpent_GivesNoAccessAndSendsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(IndexContractOperations.All, cancellationToken);
        using var authorization = new RateLimitedAuthorization(new CapabilityAuthorization(null), new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
        {
            TokenLimit = 1,
            TokensPerPeriod = 1,
            ReplenishmentPeriod = TimeSpan.FromHours(1),
            QueueLimit = 0,
            AutoReplenishment = false
        }));
        authorization.Demand(IndexActions.Read);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken, authorization: authorization);

        // Act
        AppHostAccess? actual = await Sut(server).OpenAsync(cancellationToken);

        // Assert
        await Assert.That((actual is null, host.Exchanges.Count)).IsEqualTo((true, 0));
    }

    /// <summary>
    /// Without a sign-in there is no ticket, and the launch opens as before.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenAsync_NoSignIn_GivesNoAccess(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(IndexContractOperations.All, cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken, tokens: new FixedHostTokens(null));

        // Act
        AppHostAccess? actual = await Sut(server).OpenAsync(cancellationToken);

        // Assert
        await Assert.That(actual).IsNull();
    }

    /// <summary>
    /// A host that cannot be reached gives no ticket, and the launch opens as before.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenAsync_HostThatCannotBeReached_GivesNoAccess(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(IndexContractOperations.All, cancellationToken);
        host.Stopped = true;
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        AppHostAccess? actual = await Sut(server).OpenAsync(cancellationToken);

        // Assert
        await Assert.That(actual).IsNull();
    }

    /// <summary>
    /// A ticket that is no usable ticket, here one that expired, gives no access.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenAsync_ExpiredTicket_GivesNoAccess(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = ExpiredTicketHost();
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        AppHostAccess? actual = await Sut(server).OpenAsync(cancellationToken);

        // Assert
        await Assert.That(actual).IsNull();
    }

    /// <summary>
    /// When there is no ticket, the log names the kind of the failure and nothing that the host wrote.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenAsync_ExpiredTicket_LogsTheKindOfTheFailure(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = ExpiredTicketHost();
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        await Sut(server).OpenAsync(cancellationToken);

        // Assert
        FailureLogCapture.Entry entry = await Assert.That(server.Log.Entries.Where(entry => entry.Event.Id == 3110)).HasSingleItem();
        await Assert.That((entry.Message, entry.Cause)).IsEqualTo(("The host gave no view ticket (Unavailable). The Index view opens without it.", (Exception?)null));
    }

    /// <summary>
    /// No line of the log names a ticket that was not used.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenAsync_ExpiredTicket_WritesTheTicketToNoLogLine(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = ExpiredTicketHost();
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        await Sut(server).OpenAsync(cancellationToken);

        // Assert
        await Assert.That(string.Join('\n', server.Log.Entries.Select(entry => $"{entry.Message} {entry.Cause}"))).DoesNotContain(Ticket);
    }

    // The one source of access that the Index module of the server registers.
    private static IAppHostView Sut(ConnectedIndexServer server) => server.Services.GetServices<IAppHostView>().Single();

    // A host that keeps its Index data in a database of its own and states what it offers.
    private async Task<ReferenceIndexHost> HostAsync(IReadOnlyList<string> offered, CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var hosted = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        return new ReferenceIndexHost(hosted.Catalogs, hosted.Documents, ConnectedIndex.Token, hosted.Dossiers) { Offered = offered };
    }

    // A host that states every operation and issues a ticket that expired a minute ago.
    private static ScriptedHost ExpiredTicketHost() => new ScriptedHost()
        .Answer(200, JsonSerializer.Serialize(new IndexContract(IndexContractOperations.Version, IndexContractOperations.All), JsonSerializerOptions.Web))
        .Answer(200, JsonSerializer.Serialize(new { ticket = Ticket, expiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) }));
}
