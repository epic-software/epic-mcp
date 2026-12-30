using System.Net;
using System.Text;
using Epic.Connectors.Ado.Rest.Transport;
using Epic.Connectors.GitHub.Transport;
using Epic.Providers.Http;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;
using Microsoft.Extensions.Logging;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that a failed hosted read tells a host why the provider was unavailable and how long to wait, for
/// both providers, against in-memory endpoints and a fixed clock.
/// </summary>
public sealed class HostedReadFailureTests
{
    private const string Token = "connection-fixture";
    private const string Commit = "1111111111111111111111111111111111111111";
    private const string Tree = "2222222222222222222222222222222222222222";
    private const string Blob = "3333333333333333333333333333333333333333";
    private const string LastChange = "4444444444444444444444444444444444444444";
    private const string AdoId = "10000000-0000-0000-0000-000000000001";
    private const string SecondaryLimit = """{"message":"You have exceeded a secondary rate limit."}""";
    private const int MetadataLimit = 4 * 1024 * 1024;

    // 1798545600 in Unix seconds. The headers below are written against this moment.
    private static readonly DateTimeOffset s_now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_workspace = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly WorkspaceProviderConnection s_gitHub =
        new(Guid.Parse("30000000-0000-0000-0000-000000000003"), s_workspace, "GitHub", new("https://github.com"));
    private static readonly WorkspaceProviderConnection s_ado =
        new(Guid.Parse("40000000-0000-0000-0000-000000000004"), s_workspace, "AzureDevOps", new("https://dev.azure.com/approved"));
    private static readonly ResolvedHostedRepository s_gitHubRepository =
        new(new("github", "https://github.com/owner", "42"), "Owner/ledger", "ledger", new("https://github.com/Owner/ledger.git"));
    private static readonly ResolvedHostedRepository s_adoRepository =
        new(new("ado", "https://dev.azure.com/approved", AdoId), "Finance/Ledger", "Ledger", new("https://dev.azure.com/approved/Finance/_git/Ledger"));

    /// <summary>
    /// Reports a limit with the wait the provider stated in seconds, as a date or as the reset of a quota, and
    /// never as a refused credential. GitHub asks for a minute when a 429 states no wait. A limit that is
    /// stated only in the text of a 403 has no wait. The message names the same wait.
    /// </summary>
    [Test]
    [Arguments("GitHub", HttpStatusCode.Forbidden, "X-RateLimit-Remaining: 0|X-RateLimit-Reset: 1798545690", "{}", 90, "Wait 90 seconds before retrying.")]
    [Arguments("GitHub", HttpStatusCode.Forbidden, "Retry-After: 61", "{}", 61, "Wait 61 seconds before retrying.")]
    [Arguments("GitHub", HttpStatusCode.Forbidden, "", SecondaryLimit, null, "Try again later.")]
    [Arguments("GitHub", HttpStatusCode.TooManyRequests, "", "{}", 60, "Wait 60 seconds before retrying.")]
    [Arguments("GitHub", HttpStatusCode.TooManyRequests, "Retry-After: 7", "{}", 7, "Wait 7 seconds before retrying.")]
    [Arguments("GitHub", HttpStatusCode.TooManyRequests, "Retry-After: Tue, 29 Dec 2026 12:02:05 GMT", "{}", 125, "Wait 125 seconds before retrying.")]
    [Arguments("AzureDevOps", HttpStatusCode.TooManyRequests, "Retry-After: 45", "{}", 45, "Wait 45 seconds before retrying.")]
    [Arguments("AzureDevOps", HttpStatusCode.TooManyRequests, "Retry-After: Tue, 29 Dec 2026 12:02:05 GMT", "{}", 125, "Wait 125 seconds before retrying.")]
    [Arguments("AzureDevOps", HttpStatusCode.TooManyRequests, "Retry-After: Tue, 29 Dec 2026 11:59:00 GMT", "{}", 0, "Wait 0 seconds before retrying.")]
    [Arguments("AzureDevOps", HttpStatusCode.TooManyRequests, "", "{}", null, "Try again later.")]
    [Arguments("AzureDevOps", HttpStatusCode.Forbidden, "Retry-After: 30", "{}", 30, "Wait 30 seconds before retrying.")]
    public async Task Read_ThatTheProviderLimits_IsRateLimitedWithTheStatedWait(string provider, HttpStatusCode status, string headers,
        string body, int? expectedSeconds, string expectedAdvice, CancellationToken cancellationToken)
    {
        // Arrange
        RecordingCredentialSource source = WithToken(provider);
        using var services = new FixedClockServices(_ => Answer(status, body, headers), source);

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services, provider, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.RateLimited);
        await Assert.That(failure.RetryAfter).IsEqualTo(Seconds(expectedSeconds));
        await Assert.That(failure.Message).IsEqualTo("The provider is limiting reads. " + expectedAdvice);
        await Assert.That(source.Refusals).IsEmpty();
    }

    /// <summary>
    /// Takes a 403 for a limit by the presence of its wait, also when the wait has a value that cannot be read.
    /// The wait is then the documented minimum of GitHub and not known for Azure DevOps, and the credential is not
    /// reported as refused.
    /// </summary>
    [Test]
    [Arguments("GitHub", "1.5", 60)]
    [Arguments("GitHub", "-5", 60)]
    [Arguments("GitHub", "99999999999", 60)]
    [Arguments("AzureDevOps", "1.5", null)]
    [Arguments("AzureDevOps", "-5", null)]
    [Arguments("AzureDevOps", "99999999999", null)]
    public async Task Forbidden_WithAWaitThatCannotBeRead_IsRateLimited(string provider, string wait, int? expectedSeconds,
        CancellationToken cancellationToken)
    {
        // Arrange
        RecordingCredentialSource source = WithToken(provider);
        using var services = new FixedClockServices(_ => Answer(HttpStatusCode.Forbidden, headers: "Retry-After: " + wait), source);

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services, provider, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.RateLimited);
        await Assert.That(failure.RetryAfter).IsEqualTo(Seconds(expectedSeconds));
        await Assert.That(source.Refusals).IsEmpty();
    }

    /// <summary>
    /// Tells a credential the provider does not accept from one that may not do this read, and reports either
    /// to the credential source once.
    /// </summary>
    [Test]
    [Arguments("GitHub", HttpStatusCode.Unauthorized, WorkspaceProviderUnavailableReason.CredentialRefused)]
    [Arguments("GitHub", HttpStatusCode.Forbidden, WorkspaceProviderUnavailableReason.PermissionDenied)]
    [Arguments("AzureDevOps", HttpStatusCode.Unauthorized, WorkspaceProviderUnavailableReason.CredentialRefused)]
    [Arguments("AzureDevOps", HttpStatusCode.Forbidden, WorkspaceProviderUnavailableReason.PermissionDenied)]
    public async Task Read_WhoseTokenIsRefused_StatesWhichRefusal_AndReportsTheCredentialOnce(string provider, HttpStatusCode status,
        WorkspaceProviderUnavailableReason expected, CancellationToken cancellationToken)
    {
        // Arrange
        RecordingCredentialSource source = WithToken(provider);
        using var services = new FixedClockServices(_ => Answer(status), source);

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services, provider, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(expected);
        await Assert.That(failure.RetryAfter).IsNull();
        await Assert.That(source.Refusals).HasSingleItem();
        await Assert.That(source.Refusals[0]).IsSameReferenceAs(source.Issued);
    }

    /// <summary>
    /// Keeps a refusal of a read without a token hidden content, with no reason and no report to the source.
    /// </summary>
    [Test]
    [Arguments("GitHub", HttpStatusCode.Unauthorized)]
    [Arguments("GitHub", HttpStatusCode.Forbidden)]
    [Arguments("GitHub", HttpStatusCode.NotFound)]
    [Arguments("AzureDevOps", HttpStatusCode.Unauthorized)]
    [Arguments("AzureDevOps", HttpStatusCode.Forbidden)]
    [Arguments("AzureDevOps", HttpStatusCode.NotFound)]
    public async Task AnonymousRead_ThatIsRefused_IsNotFoundWithoutAReason(string provider, HttpStatusCode status, CancellationToken cancellationToken)
    {
        // Arrange
        var source = new RecordingCredentialSource(ProviderCredential.Anonymous(provider));
        using var services = new FixedClockServices(_ => Answer(status), source);

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services, provider, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.NotFound);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.Unspecified);
        await Assert.That(failure.RetryAfter).IsNull();
        await Assert.That(source.Refusals).IsEmpty();
    }

    /// <summary>
    /// Takes a GitHub 403 whose message is no valid text for a refusal that names no limit: the credential may not do
    /// the read and is reported once, and without a token the content is hidden. The read is not sent again.
    /// </summary>
    [Test]
    [Arguments(true, WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.PermissionDenied, 1)]
    [Arguments(false, WorkspaceProviderFailure.NotFound, WorkspaceProviderUnavailableReason.Unspecified, 0)]
    public async Task GitHubForbidden_WithAMessageThatIsNoText_IsARefusal(bool withToken, WorkspaceProviderFailure expectedFailure,
        WorkspaceProviderUnavailableReason expectedReason, int expectedRefusals, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        RecordingCredentialSource source = withToken ? WithToken("GitHub") : new(ProviderCredential.Anonymous("GitHub"));
        using HostedTestServices services = BehindPipeline("GitHub", _ =>
        {
            sent++;
            return Answer(HttpStatusCode.Forbidden, """{"message":"\ud800"}""");
        }, source);

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services.Reader, "GitHub", cancellationToken);

        // Assert
        await Assert.That((failure.Failure, failure.Reason)).IsEqualTo((expectedFailure, expectedReason));
        await Assert.That(sent).IsEqualTo(1);
        await Assert.That(source.Refusals.Count).IsEqualTo(expectedRefusals);
    }

    /// <summary>
    /// Reports a 408 and every status from 500 to 599 as an outage, with the wait when the provider stated one.
    /// That includes the statuses after which the request is not sent again, such as 500. The message names the
    /// same wait.
    /// </summary>
    [Test]
    [Arguments("GitHub", HttpStatusCode.ServiceUnavailable, "", null, "")]
    [Arguments("GitHub", HttpStatusCode.ServiceUnavailable, "Retry-After: 40", 40, " Wait 40 seconds before retrying.")]
    [Arguments("GitHub", HttpStatusCode.ServiceUnavailable, "Retry-After: Tue, 29 Dec 2026 12:01:15 GMT", 75, " Wait 75 seconds before retrying.")]
    [Arguments("GitHub", HttpStatusCode.RequestTimeout, "", null, "")]
    [Arguments("AzureDevOps", HttpStatusCode.RequestTimeout, "", null, "")]
    [Arguments("AzureDevOps", HttpStatusCode.ServiceUnavailable, "", null, "")]
    [Arguments("AzureDevOps", HttpStatusCode.ServiceUnavailable, "Retry-After: 50", 50, " Wait 50 seconds before retrying.")]
    [Arguments("AzureDevOps", HttpStatusCode.BadGateway, "", null, "")]
    [Arguments("AzureDevOps", HttpStatusCode.GatewayTimeout, "", null, "")]
    [Arguments("GitHub", HttpStatusCode.InternalServerError, "", null, "")]
    [Arguments("GitHub", HttpStatusCode.InternalServerError, "Retry-After: 30", 30, " Wait 30 seconds before retrying.")]
    [Arguments("GitHub", HttpStatusCode.NotImplemented, "", null, "")]
    [Arguments("GitHub", (HttpStatusCode)599, "Retry-After: 35", 35, " Wait 35 seconds before retrying.")]
    [Arguments("AzureDevOps", HttpStatusCode.InternalServerError, "", null, "")]
    [Arguments("AzureDevOps", HttpStatusCode.InternalServerError, "Retry-After: 45", 45, " Wait 45 seconds before retrying.")]
    [Arguments("AzureDevOps", HttpStatusCode.HttpVersionNotSupported, "", null, "")]
    [Arguments("AzureDevOps", (HttpStatusCode)599, "Retry-After: 55", 55, " Wait 55 seconds before retrying.")]
    public async Task Read_AnsweredWithAFailureOfTheProvider_IsAnOutageWithTheStatedWait(string provider, HttpStatusCode status, string headers,
        int? expectedSeconds, string expectedAdvice, CancellationToken cancellationToken)
    {
        // Arrange
        RecordingCredentialSource source = WithToken(provider);
        using var services = new FixedClockServices(_ => Answer(status, headers: headers), source);

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services, provider, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.Outage);
        await Assert.That(failure.RetryAfter).IsEqualTo(Seconds(expectedSeconds));
        await Assert.That(failure.Message).IsEqualTo("The provider could not complete the read." + expectedAdvice);
        await Assert.That(source.Refusals).IsEmpty();
    }

    /// <summary>
    /// Reports a read that got no answer as an outage without a wait: a transport fault, and a connection that
    /// was not made in time. The failure of the transport is not attached.
    /// </summary>
    [Test]
    [Arguments("GitHub", false)]
    [Arguments("GitHub", true)]
    [Arguments("AzureDevOps", false)]
    [Arguments("AzureDevOps", true)]
    public async Task Read_WithoutAnAnswer_IsAnOutage(string provider, bool timedOut, CancellationToken cancellationToken)
    {
        // Arrange
        RecordingCredentialSource source = WithToken(provider);
        using var services = new FixedClockServices(_ => throw (timedOut
            ? new TaskCanceledException("connect", new TimeoutException())
            : new HttpRequestException("connection reset")), source);

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services, provider, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.Outage);
        await Assert.That(failure.RetryAfter).IsNull();
        await Assert.That(failure.InnerException).IsNull();
        await Assert.That(source.Refusals).IsEmpty();
    }

    /// <summary>
    /// States no reason and no wait for any other status that is no usable answer, whatever its headers say. The
    /// statuses beside the range of an outage are shown at both ends.
    /// </summary>
    [Test]
    [Arguments("GitHub", HttpStatusCode.MovedPermanently)]
    [Arguments("GitHub", HttpStatusCode.BadRequest)]
    [Arguments("GitHub", HttpStatusCode.Conflict)]
    [Arguments("GitHub", HttpStatusCode.UnprocessableEntity)]
    [Arguments("GitHub", (HttpStatusCode)499)]
    [Arguments("GitHub", (HttpStatusCode)600)]
    [Arguments("AzureDevOps", HttpStatusCode.PartialContent)]
    [Arguments("AzureDevOps", HttpStatusCode.BadRequest)]
    [Arguments("AzureDevOps", HttpStatusCode.Conflict)]
    [Arguments("AzureDevOps", (HttpStatusCode)499)]
    [Arguments("AzureDevOps", (HttpStatusCode)600)]
    public async Task Read_AnsweredWithAnotherStatus_StatesNoReason(string provider, HttpStatusCode status, CancellationToken cancellationToken)
    {
        // Arrange
        RecordingCredentialSource source = WithToken(provider);
        using var services = new FixedClockServices(_ => Answer(status, headers: "Retry-After: 30"), source);

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services, provider, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.Unspecified);
        await Assert.That(failure.RetryAfter).IsNull();
        await Assert.That(source.Refusals).IsEmpty();
    }

    /// <summary>
    /// States no reason for a credential that may not be sent, and sends nothing.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task Read_WithACredentialThatMayNotBeSent_StatesNoReason_AndSendsNothing(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        var source = new RecordingCredentialSource(ProviderCredential.PersonalToken(provider, ProviderGrant.Host, Token));
        using var services = new FixedClockServices(_ =>
        {
            sent++;
            return Answer(HttpStatusCode.OK);
        }, source);

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services, provider, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.Unspecified);
        await Assert.That(failure.RetryAfter).IsNull();
        await Assert.That(source.Refusals).IsEmpty();
        await Assert.That(sent).IsEqualTo(0);
    }

    /// <summary>
    /// Reports a file one byte over the limit of its request as too large, whether or not the provider
    /// declares its length.
    /// </summary>
    [Test]
    [Arguments("GitHub", true)]
    [Arguments("GitHub", false)]
    [Arguments("AzureDevOps", true)]
    [Arguments("AzureDevOps", false)]
    public async Task ReadFile_OneByteOverItsLimit_IsTooLarge(string provider, bool declaresLength, CancellationToken cancellationToken)
    {
        // Arrange
        RecordingCredentialSource source = WithToken(provider);
        using var services = new FixedClockServices(request => FileAnswer(request, new byte[33], declaresLength), source);
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadFilesAsync(connection, repository, Commit,
            [new HostedFileRequest("README.md", 32)], cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.ResponseTooLarge);
        await Assert.That(failure.RetryAfter).IsNull();
        await Assert.That(source.Refusals).IsEmpty();
    }

    /// <summary>
    /// Reads a file that is exactly as large as its request accepts.
    /// </summary>
    [Test]
    [Arguments("GitHub", true)]
    [Arguments("GitHub", false)]
    [Arguments("AzureDevOps", true)]
    [Arguments("AzureDevOps", false)]
    public async Task ReadFile_ExactlyAtItsLimit_IsRead(string provider, bool declaresLength, CancellationToken cancellationToken)
    {
        // Arrange
        byte[] content = Enumerable.Range(1, 32).Select(value => (byte)value).ToArray();
        using var services = new FixedClockServices(request => FileAnswer(request, content, declaresLength), WithToken(provider));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        HostedFile[] files = await services.Reader.ReadFilesAsync(connection, repository, Commit,
            [new HostedFileRequest("README.md", 32)], cancellationToken);

        // Assert
        await Assert.That(files).HasSingleItem();
        await Assert.That(files[0].Content.SequenceEqual(content)).IsTrue();
        await Assert.That(files[0].LastChangedCommit).IsEqualTo(LastChange);
    }

    /// <summary>
    /// Reports metadata one byte over the 4 MiB of a read that states no limit of its own as too large.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task Metadata_OneByteOverTheCommonLimit_IsTooLarge(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        using var services = new FixedClockServices(_ => Answer(HttpStatusCode.OK, BranchPage(provider).PadRight(MetadataLimit + 1)),
            WithToken(provider));

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services, provider, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.ResponseTooLarge);
    }

    /// <summary>
    /// Keeps the reason of an answer that is too large when it is read behind the pipeline of the provider, and
    /// does not send the read again.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task Metadata_OverTheCommonLimit_BehindTheProviderPipeline_IsTooLargeAndSentOnce(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = BehindPipeline(provider, _ =>
        {
            sent++;
            return Answer(HttpStatusCode.OK, BranchPage(provider).PadRight(MetadataLimit + 1));
        }, WithToken(provider));

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services.Reader, provider, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.ResponseTooLarge);
        await Assert.That(sent).IsEqualTo(1);
    }

    /// <summary>
    /// Reports a body that cannot be decoded as an outage without a wait, logs it once as a read that did not
    /// complete, and passes on nothing of the exception.
    /// </summary>
    [Test]
    [Arguments("GitHub", HttpStatusCode.OK, false)]
    [Arguments("GitHub", HttpStatusCode.OK, true)]
    [Arguments("GitHub", HttpStatusCode.Forbidden, false)]
    [Arguments("GitHub", HttpStatusCode.Forbidden, true)]
    [Arguments("AzureDevOps", HttpStatusCode.OK, false)]
    [Arguments("AzureDevOps", HttpStatusCode.OK, true)]
    public async Task Read_WhoseBodyCannotBeDecoded_IsAnOutage_AndIsLoggedOnce(string provider, HttpStatusCode status, bool invalidOperation,
        CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        var log = new DesignerProviderTests.CapturedProviderLog();
        RecordingCredentialSource source = WithToken(provider);
        using HostedTestServices services = BehindPipeline(provider, _ =>
        {
            sent++;
            return new(status)
            {
                Content = new UndecodableContent(invalidOperation
                    ? new InvalidOperationException("decoder-detail")
                    : new InvalidDataException("decoder-detail"))
            };
        }, source, log);

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services.Reader, provider, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.Outage);
        await Assert.That(failure.RetryAfter).IsNull();
        await Assert.That(failure.ToString()).DoesNotContain("decoder-detail", StringComparison.Ordinal);
        await Assert.That(source.Refusals).IsEmpty();
        await Assert.That(sent).IsEqualTo(1);
        await Assert.That(log.Messages).HasSingleItem();
        await Assert.That(log.Messages.First()).EndsWith("did not complete: Protocol.", StringComparison.Ordinal);
    }

    /// <summary>
    /// Sends a read again when its body breaks off, and returns the answer that arrives whole.
    /// </summary>
    [Test]
    [Arguments("GitHub", false)]
    [Arguments("GitHub", true)]
    [Arguments("AzureDevOps", false)]
    [Arguments("AzureDevOps", true)]
    public async Task Read_WhoseBodyBreaksOffOnce_IsSentAgainAndRead(string provider, bool requestFault, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = BehindPipeline(provider, _ => ++sent == 1
            ? BrokenOff(requestFault)
            : Answer(HttpStatusCode.OK, BranchPage(provider)), WithToken(provider));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        HostedBranch[] branches = await services.Reader.ListBranchesAsync(connection, repository, cancellationToken);

        // Assert
        await Assert.That(branches).IsEquivalentTo(new[] { new HostedBranch("refs/heads/main", Commit) }, CollectionOrdering.Matching);
        await Assert.That(sent).IsEqualTo(2);
    }

    /// <summary>
    /// Reports a read whose body breaks off on each of its three attempts as an outage.
    /// </summary>
    [Test]
    [Arguments("GitHub", false)]
    [Arguments("GitHub", true)]
    [Arguments("AzureDevOps", false)]
    [Arguments("AzureDevOps", true)]
    public async Task Read_WhoseBodyBreaksOffOnEveryAttempt_IsAnOutage(string provider, bool requestFault, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = BehindPipeline(provider, _ =>
        {
            sent++;
            return BrokenOff(requestFault);
        }, WithToken(provider));

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services.Reader, provider, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.Outage);
        await Assert.That(failure.RetryAfter).IsNull();
        await Assert.That(sent).IsEqualTo(3);
    }

    /// <summary>
    /// Keeps a defect of the caller, an address outside the GitHub API, the exception of the GitHub transport and
    /// no outage of the provider. Nothing is sent.
    /// </summary>
    [Test]
    public async Task Read_OfAnAddressOutsideTheGitHubApi_KeepsTheExceptionOfTheTransport(CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        var log = new DesignerProviderTests.CapturedProviderLog();
        using HostedTestServices services = BehindPipeline("GitHub", _ =>
        {
            sent++;
            return Answer(HttpStatusCode.OK);
        }, WithToken("GitHub"), log);
        var route = new HostedProviderRoute(new Uri("https://api.github.example/user/repos"), "/user/repos");

        // Act
        Func<Task> act = () => services.GitHubHttp.JsonAsync(HostedReadAccess.Discover(s_gitHub), route, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(sent).IsEqualTo(0);
        await Assert.That(log.Messages).IsEmpty();
    }

    /// <summary>
    /// Keeps a defect of the caller, an address outside the organization of the connection, an exception of its
    /// own and no outage of the provider. Nothing is sent.
    /// </summary>
    [Test]
    public async Task Read_OfAnAddressOutsideTheOrganization_KeepsTheExceptionOfTheTransport(CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        var log = new DesignerProviderTests.CapturedProviderLog();
        using HostedTestServices services = BehindPipeline("AzureDevOps", _ =>
        {
            sent++;
            return Answer(HttpStatusCode.OK);
        }, WithToken("AzureDevOps"), log);
        var route = new HostedProviderRoute(new Uri("https://dev.azure.com/another/_apis/git/repositories"), "/repositories");

        // Act
        Func<Task> act = () => services.AdoHttp.JsonAsync(HostedReadAccess.Discover(s_ado), route, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(sent).IsEqualTo(0);
        await Assert.That(log.Messages).IsEmpty();
    }

    /// <summary>
    /// Passes on the failure of a credential source as it is, with its reason and its wait, on the first page
    /// of a list and on a later one. Nothing is sent for the page that got no credential.
    /// </summary>
    [Test]
    [Arguments("GitHub", 1)]
    [Arguments("GitHub", 2)]
    [Arguments("AzureDevOps", 1)]
    [Arguments("AzureDevOps", 2)]
    public async Task PagedRead_WhoseCredentialSourceFails_KeepsTheFailureOfTheSource(string provider, int failingPage,
        CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        var stated = WorkspaceProviderException.RateLimited("No token can be issued now.", TimeSpan.FromSeconds(75));
        var source = new SourceThatFails(ProviderCredential.Installation(provider, Token), failingPage, stated);
        using var services = new FixedClockServices(_ =>
        {
            sent++;
            return UnfinishedBranchPage(provider);
        }, source);

        // Act
        WorkspaceProviderException failure = await FailedBranchListAsync(services, provider, cancellationToken);

        // Assert
        await Assert.That(failure).IsSameReferenceAs(stated);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.RateLimited);
        await Assert.That(failure.RetryAfter).IsEqualTo(TimeSpan.FromSeconds(75));
        await Assert.That(sent).IsEqualTo(failingPage - 1);
    }

    /// <summary>
    /// Logs a hidden later page as the unfinished list its caller receives, and a hidden first page as hidden.
    /// </summary>
    [Test]
    [Arguments("GitHub", 1, "answered 404 and is reported as hidden.")]
    [Arguments("GitHub", 2, "answered 404: GitHub did not complete the branch list.")]
    [Arguments("AzureDevOps", 1, "answered 404 and is reported as hidden.")]
    [Arguments("AzureDevOps", 2, "answered 404: Azure DevOps did not complete the branch list.")]
    public async Task HiddenPage_IsLoggedAsTheFailureTheCallerReceives(string provider, int hiddenPage, string expected,
        CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        var log = new DesignerProviderTests.CapturedProviderLog();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(_ =>
            ++sent == hiddenPage ? Answer(HttpStatusCode.NotFound) : UnfinishedBranchPage(provider)), WithToken(provider), log);

        // Act
        await FailedBranchListAsync(services.Reader, provider, cancellationToken);

        // Assert
        await Assert.That(sent).IsEqualTo(hiddenPage);
        await Assert.That(log.Messages).HasSingleItem();
        await Assert.That(log.Messages.First()).EndsWith(expected, StringComparison.Ordinal);
    }

    /// <summary>
    /// Logs a GitHub repository listing that is hidden from a read without a token as hidden content and no
    /// warning, because a workspace without a token is an expected state. The caller is told what a listing needs.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.Unauthorized, "answered 401 and is reported as hidden.")]
    [Arguments(HttpStatusCode.Forbidden, "answered 403 and is reported as hidden.")]
    public async Task HiddenListing_WithoutAToken_IsLoggedAsInformation(HttpStatusCode status, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        var log = new LeveledLog();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(_ => Answer(status, """{"message":"answer-detail"}""")),
            new RecordingCredentialSource(ProviderCredential.Anonymous("GitHub")), log);

        // Act
        WorkspaceProviderException? whole = await Assert.That(() => services.Reader.ListAsync(s_gitHub, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();
        WorkspaceProviderException? page = await Assert.That(() => services.Reader.ListPageAsync(s_gitHub, null, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(whole!.Message).Contains("requires an approved workspace credential", StringComparison.Ordinal);
        await Assert.That(page!.Message).IsEqualTo(whole.Message);
        await Assert.That(log.Entries).IsEquivalentTo(new[]
        {
            (LogLevel.Information, "Provider read of GitHub /user/repos " + expected),
            (LogLevel.Information, "Provider read of GitHub /user/repos " + expected)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Logs a later page of the GitHub repository listing that is hidden as a warning about the list its caller
    /// did not get.
    /// </summary>
    [Test]
    public async Task HiddenLaterPageOfAListing_IsLoggedAsAWarning(CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        var log = new LeveledLog();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(_ => ++sent == 1
            ? Answer(HttpStatusCode.OK, "[" + string.Join(',', Enumerable.Range(1, 100)
                .Select(number => $$$"""{"id":{{{number}}},"name":"repo-{{{number}}}","owner":{"login":"Owner"}}""")) + "]")
            : Answer(HttpStatusCode.NotFound)), new RecordingCredentialSource(ProviderCredential.PersonalToken("GitHub", ProviderGrant.Workspace, Token)), log);
        string? cursor = (await services.Reader.ListPageAsync(s_gitHub, null, cancellationToken)).NextCursor;

        // Act
        await Assert.That(() => services.Reader.ListPageAsync(s_gitHub, cursor, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(log.Entries).IsEquivalentTo(new[]
        {
            (LogLevel.Warning, "Provider read of GitHub /user/repos answered 404: "
                + "GitHub did not complete the repository list. Paste a repository URL to link it directly.")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reports a hidden second page of the whole GitHub repository listing as a list that is not complete, and logs it
    /// as a warning. A connection that read the first page may list repositories.
    /// </summary>
    [Test]
    public async Task HiddenLaterPageOfTheWholeListing_IsAnIncompleteListAndAWarning(CancellationToken cancellationToken)
    {
        // Arrange
        const string Incomplete = "GitHub did not complete the repository list. Paste a repository URL to link it directly.";
        int sent = 0;
        var log = new LeveledLog();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(_ => ++sent == 1
            ? Answer(HttpStatusCode.OK, "[" + string.Join(',', Enumerable.Range(1, 100)
                .Select(number => $$$"""{"id":{{{number}}},"name":"repo-{{{number}}}","owner":{"login":"Owner"}}""")) + "]")
            : Answer(HttpStatusCode.NotFound)), new RecordingCredentialSource(ProviderCredential.PersonalToken("GitHub", ProviderGrant.Workspace, Token)), log);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ListAsync(s_gitHub, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That((failure!.Failure, failure.Message)).IsEqualTo((WorkspaceProviderFailure.Unavailable, Incomplete));
        await Assert.That(sent).IsEqualTo(2);
        await Assert.That(log.Entries).IsEquivalentTo(new[]
        {
            (LogLevel.Warning, "Provider read of GitHub /user/repos answered 404: " + Incomplete)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reads metadata of exactly the 4 MiB of a read that states no limit of its own.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task Metadata_ExactlyAtTheCommonLimit_IsRead(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        using var services = new FixedClockServices(_ => Answer(HttpStatusCode.OK, BranchPage(provider).PadRight(MetadataLimit)),
            WithToken(provider));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        HostedBranch[] branches = await services.Reader.ListBranchesAsync(connection, repository, cancellationToken);

        // Assert
        await Assert.That(branches).IsEquivalentTo(new[] { new HostedBranch("refs/heads/main", Commit) }, CollectionOrdering.Matching);
    }

    private static Task<WorkspaceProviderException> FailedBranchListAsync(FixedClockServices services, string provider,
        CancellationToken cancellationToken) => FailedBranchListAsync(services.Reader, provider, cancellationToken);

    private static async Task<WorkspaceProviderException> FailedBranchListAsync(HostedRepositoryReader reader, string provider,
        CancellationToken cancellationToken)
    {
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);
        return (await Assert.That(() => reader.ListBranchesAsync(connection, repository, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>())!;
    }

    /// <summary>
    /// Composes the reader over the retry and timeout pipeline a host gives the provider.
    /// </summary>
    private static HostedTestServices BehindPipeline(string provider, Func<HttpRequestMessage, HttpResponseMessage> respond,
        IProviderCredentials credentials, DesignerProviderTests.CapturedProviderLog? log = null) =>
        new(new ProviderPipeline(provider == "GitHub" ? ProviderEndpoint.GitHub : ProviderEndpoint.AzureDevOps,
            new DesignerProviderTests.CallbackHandler(respond), TimeProvider.System), credentials, log);

    private static RecordingCredentialSource WithToken(string provider) => new(ProviderCredential.Installation(provider, Token));

    private static (WorkspaceProviderConnection Connection, ResolvedHostedRepository Repository) Target(string provider) =>
        provider == "GitHub" ? (s_gitHub, s_gitHubRepository) : (s_ado, s_adoRepository);

    private static TimeSpan? Seconds(int? value) => value is { } seconds ? TimeSpan.FromSeconds(seconds) : null;

    private static string BranchPage(string provider) => provider == "GitHub"
        ? $$$"""[{"name":"main","commit":{"sha":"{{{Commit}}}"}}]"""
        : $$"""{"value":[{"name":"refs/heads/main","objectId":"{{Commit}}"}]}""";

    /// <summary>
    /// Answers a page of branches that another page follows: a full one on GitHub, one with a continuation on
    /// Azure DevOps.
    /// </summary>
    private static HttpResponseMessage UnfinishedBranchPage(string provider) => provider == "GitHub"
        ? Answer(HttpStatusCode.OK, "[" + string.Join(',', Enumerable.Range(1, 100)
            .Select(number => $$$"""{"name":"branch-{{{number}}}","commit":{"sha":"{{{Commit}}}"}}""")) + "]")
        : Answer(HttpStatusCode.OK, BranchPage(provider), "x-ms-continuationtoken: next");

    /// <summary>
    /// Answers every request of a file read of either provider, with the given bytes as the file.
    /// </summary>
    private static HttpResponseMessage FileAnswer(HttpRequestMessage request, byte[] content, bool declaresLength) =>
        request.RequestUri!.Segments[^1] switch
        {
            Commit => Answer(HttpStatusCode.OK, $$$"""{"sha":"{{{Commit}}}","tree":{"sha":"{{{Tree}}}"}}"""),
            Tree => Answer(HttpStatusCode.OK, $$"""{"sha":"{{Tree}}","tree":[{"path":"README.md","type":"blob","mode":"100644","sha":"{{Blob}}"}]}"""),
            "items" => Answer(HttpStatusCode.OK, $$"""{"path":"/README.md","gitObjectType":"blob","objectId":"{{Blob}}"}"""),
            Blob => new(HttpStatusCode.OK) { Content = declaresLength ? new ByteArrayContent(content) : new UndeclaredLengthContent(content) },
            _ => Answer(HttpStatusCode.OK, request.RequestUri.Host == "api.github.com"
                ? $$"""[{"sha":"{{LastChange}}"}]"""
                : $$"""{"value":[{"commitId":"{{LastChange}}"}]}""")
        };

    /// <summary>
    /// Builds an answer. Headers are written as <c>Name: value</c>, parted by a vertical bar.
    /// </summary>
    private static HttpResponseMessage Answer(HttpStatusCode status, string body = "{}", string headers = "")
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        foreach (string header in headers.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = header.Split(": ", 2);
            response.Headers.TryAddWithoutValidation(parts[0], parts[1]);
        }

        return response;
    }

    /// <summary>
    /// Composes the reader over an in-memory endpoint with a clock that stands still, so a wait that is stated
    /// as a moment has one exact length.
    /// </summary>
    private sealed class FixedClockServices : IDisposable
    {
        private readonly DesignerProviderTests.CallbackHandler _handler;
        private readonly GitHubTransport _gitHub;
        private readonly AdoRestTransport _ado;

        internal FixedClockServices(Func<HttpRequestMessage, HttpResponseMessage> respond, IProviderCredentials credentials)
        {
            _handler = new(respond);
            _gitHub = new(_handler, TimeProvider.System);
            _ado = new(_handler, TimeProvider.System);
            var clock = new FixedClock(s_now);
            Reader = new(() => new HostedProviderHttp(_gitHub, credentials, clock, null), () => new HostedProviderHttp(_ado, credentials, clock, null));
        }

        internal HostedRepositoryReader Reader { get; }

        public void Dispose()
        {
            _ado.Dispose();
            _gitHub.Dispose();
            _handler.Dispose();
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>
    /// Issues one credential until a chosen request, which it fails as a host that can issue none does.
    /// </summary>
    private sealed class SourceThatFails(ProviderCredential issued, int failingRequest, WorkspaceProviderException failure) : IProviderCredentials
    {
        private int _asked;

        public ProviderCredential ForHost(string provider) =>
            throw new InvalidOperationException("A hosted read never uses the host grant.");

        public ProviderCredential ForConnection(WorkspaceProviderConnection connection) =>
            throw new InvalidOperationException("A hosted read asks with its access and its repositories.");

        public bool IsConfigured(string provider) => false;

        public ValueTask<ProviderCredential> ForConnectionAsync(ProviderCredentialRequest request, CancellationToken cancellationToken) =>
            ++_asked == failingRequest ? throw failure : ValueTask.FromResult(issued);
    }

    /// <summary>
    /// Answers 200 with a body that breaks off, reported as either of the two faults a connection can report.
    /// </summary>
    private static HttpResponseMessage BrokenOff(bool requestFault) => new(HttpStatusCode.OK)
    {
        Content = new UndecodableContent(requestFault ? new HttpRequestException("The body broke off.") : new IOException("The body broke off."))
    };

    /// <summary>
    /// Keeps the level and the text of each entry.
    /// </summary>
    private sealed class LeveledLog : ILogger
    {
        internal List<(LogLevel Level, string Text)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception) + exception));
    }

    /// <summary>
    /// Hands out a body whose read fails, as a decompressing stream does on corrupt data.
    /// </summary>
    private sealed class UndecodableContent(Exception failure) : HttpContent
    {
        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new UndecodableStream(failure));

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => Task.FromException(failure);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class UndecodableStream(Exception failure) : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(failure);
    }

    /// <summary>
    /// Sends bytes without a declared length, as a chunked answer does.
    /// </summary>
    private sealed class UndeclaredLengthContent(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(bytes, 0, bytes.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
