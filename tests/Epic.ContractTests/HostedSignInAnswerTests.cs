using System.Net;
using System.Text;
using Epic.Providers.Http;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that a sign-in answer of Azure DevOps, a redirect or a 203, counts as a refused credential on every
/// path through the hosted reader and is neither followed nor read, and that GitHub keeps its own rules.
/// </summary>
public sealed class HostedSignInAnswerTests
{
    private const string Commit = "1111111111111111111111111111111111111111";
    private const string Tree = "2222222222222222222222222222222222222222";
    private const string Blob = "3333333333333333333333333333333333333333";
    private const string AdoId = "10000000-0000-0000-0000-000000000001";
    private const string SignInAddress = "https://sign-in.example/page";
    private const string Token = "connection-fixture";

    // The token as Azure DevOps receives it: Base64 of ":connection-fixture".
    private const string EncodedToken = "OmNvbm5lY3Rpb24tZml4dHVyZQ==";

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
    /// Names a read for each path through the reader: metadata with and without a required status, metadata with
    /// a limit of its own, a page with a continuation and a commit that may be missing.
    /// </summary>
    public enum Read
    {
        /// <summary>Metadata of any success status.</summary>
        Repository,

        /// <summary>Metadata with a limit of its own.</summary>
        Tree,

        /// <summary>A page with a continuation.</summary>
        Branches,

        /// <summary>A commit whose absence is an expected result.</summary>
        Commit
    }

    /// <summary>
    /// Takes every sign-in answer to a request with a token as a refused credential, reports it once and sends
    /// nothing more. The range of redirects is shown at both ends.
    /// </summary>
    [Test]
    [Arguments(Read.Tree, 203)]
    [Arguments(Read.Tree, 300)]
    [Arguments(Read.Tree, 301)]
    [Arguments(Read.Tree, 302)]
    [Arguments(Read.Tree, 307)]
    [Arguments(Read.Tree, 399)]
    [Arguments(Read.Branches, 203)]
    [Arguments(Read.Branches, 302)]
    [Arguments(Read.Repository, 203)]
    [Arguments(Read.Repository, 302)]
    [Arguments(Read.Commit, 203)]
    [Arguments(Read.Commit, 302)]
    public async Task AzureDevOps_SignInAnswerToAToken_IsARefusedCredential_AndIsNotFollowedOrRead(Read read, int status,
        CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using var page = new UnreadPage();
        RecordingCredentialSource source = WithToken("AzureDevOps");
        using HostedTestServices services = Services(_ =>
        {
            sent++;
            return SignIn(status, page);
        }, source);

        // Act
        WorkspaceProviderException failure = await FailedAsync(services, read, s_ado, s_adoRepository, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.CredentialRefused);
        await Assert.That(failure.RetryAfter).IsNull();
        await Assert.That(failure.ToString()).DoesNotContain("sign-in.example", StringComparison.Ordinal);
        await Assert.That(source.Refusals).HasSingleItem();
        await Assert.That(source.Refusals[0]).IsSameReferenceAs(source.Issued);
        await Assert.That(sent).IsEqualTo(1);
        await Assert.That(page.Reads).IsEqualTo(0);
    }

    /// <summary>
    /// Takes a sign-in answer as a refused credential behind the pipeline of the provider too, where a 203 and a
    /// redirect leave by different paths, and does not send the read again.
    /// </summary>
    [Test]
    [Arguments(203)]
    [Arguments(302)]
    public async Task AzureDevOps_SignInAnswerBehindTheProviderPipeline_IsARefusedCredential_AndIsSentOnce(int status,
        CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using var page = new UnreadPage();
        RecordingCredentialSource source = WithToken("AzureDevOps");
        using var services = new HostedTestServices(new ProviderPipeline(ProviderEndpoint.AzureDevOps,
            new DesignerProviderTests.CallbackHandler(_ =>
            {
                sent++;
                return SignIn(status, page);
            }), TimeProvider.System), source);

        // Act
        WorkspaceProviderException failure = await FailedAsync(services, Read.Branches, s_ado, s_adoRepository, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.CredentialRefused);
        await Assert.That(source.Refusals).HasSingleItem();
        await Assert.That(source.Refusals[0]).IsSameReferenceAs(source.Issued);
        await Assert.That(sent).IsEqualTo(1);
        await Assert.That(page.Reads).IsEqualTo(0);
    }

    /// <summary>
    /// Takes a sign-in answer to the bytes of a file as a refused credential and never as the content of the file.
    /// </summary>
    [Test]
    [Arguments(203)]
    [Arguments(302)]
    public async Task AzureDevOps_SignInAnswerToAFile_IsARefusedCredential_AndNotItsContent(int status, CancellationToken cancellationToken)
    {
        // Arrange
        var requested = new List<string>();
        using var page = new UnreadPage();
        RecordingCredentialSource source = WithToken("AzureDevOps");
        using HostedTestServices services = Services(request =>
        {
            requested.Add(request.RequestUri!.Segments[^1]);
            return requested.Count == 1
                ? Json(HttpStatusCode.OK, $$"""{"path":"/README.md","gitObjectType":"blob","objectId":"{{Blob}}"}""")
                : SignIn(status, page);
        }, source);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadFilesAsync(s_ado, s_adoRepository, Commit,
            [new HostedFileRequest("README.md", 1024)], cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.CredentialRefused);
        await Assert.That(source.Refusals).HasSingleItem();
        await Assert.That(requested).IsEquivalentTo(new[] { "items", Blob }, CollectionOrdering.Matching);
        await Assert.That(page.Reads).IsEqualTo(0);
    }

    /// <summary>
    /// Takes the same answers to a read without a token as hidden content, as a 401 is there.
    /// </summary>
    [Test]
    [Arguments(Read.Tree, 203)]
    [Arguments(Read.Tree, 301)]
    [Arguments(Read.Tree, 302)]
    [Arguments(Read.Tree, 307)]
    [Arguments(Read.Branches, 203)]
    [Arguments(Read.Branches, 302)]
    [Arguments(Read.Repository, 203)]
    [Arguments(Read.Commit, 302)]
    public async Task AzureDevOps_SignInAnswerToAnAnonymousRead_IsNotFound(Read read, int status, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using var page = new UnreadPage();
        var source = new RecordingCredentialSource(ProviderCredential.Anonymous("AzureDevOps"));
        using HostedTestServices services = Services(_ =>
        {
            sent++;
            return SignIn(status, page);
        }, source);

        // Act
        WorkspaceProviderException failure = await FailedAsync(services, read, s_ado, s_adoRepository, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.NotFound);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.Unspecified);
        await Assert.That(source.Refusals).IsEmpty();
        await Assert.That(sent).IsEqualTo(1);
        await Assert.That(page.Reads).IsEqualTo(0);
    }

    /// <summary>
    /// Reports a sign-in answer to a later page of an anonymous list as an unfinished list, as every hidden
    /// later page is.
    /// </summary>
    [Test]
    public async Task AzureDevOps_SignInAnswerToALaterAnonymousPage_IsAnIncompleteList(CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using var page = new UnreadPage();
        using HostedTestServices services = Services(_ =>
        {
            if (sent++ > 0)
            {
                return SignIn(302, page);
            }

            HttpResponseMessage first = Json(HttpStatusCode.OK, $$"""{"value":[{"name":"refs/heads/main","objectId":"{{Commit}}"}]}""");
            first.Headers.Add("x-ms-continuationtoken", "next");
            return first;
        }, new RecordingCredentialSource(ProviderCredential.Anonymous("AzureDevOps")));

        // Act
        WorkspaceProviderException failure = await FailedAsync(services, Read.Branches, s_ado, s_adoRepository, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.Unspecified);
        await Assert.That(sent).IsEqualTo(2);
    }

    /// <summary>
    /// Leaves the statuses beside a sign-in answer what they were: an answer that is not usable, which says
    /// nothing about the credential.
    /// </summary>
    [Test]
    [Arguments(202)]
    [Arguments(204)]
    [Arguments(299)]
    [Arguments(400)]
    public async Task AzureDevOps_StatusBesideASignInAnswer_SaysNothingAboutTheCredential(int status, CancellationToken cancellationToken)
    {
        // Arrange
        RecordingCredentialSource source = WithToken("AzureDevOps");
        using HostedTestServices services = Services(_ => Json((HttpStatusCode)status, "{}"), source);

        // Act
        WorkspaceProviderException failure = await FailedAsync(services, Read.Tree, s_ado, s_adoRepository, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.Unspecified);
        await Assert.That(source.Refusals).IsEmpty();
    }

    /// <summary>
    /// Keeps a redirect of GitHub an answer that is not usable, with and without a token: it can mean a renamed
    /// repository, so it refuses no credential and hides nothing. It is not followed either.
    /// </summary>
    [Test]
    [Arguments(301, false)]
    [Arguments(302, false)]
    [Arguments(301, true)]
    [Arguments(302, true)]
    public async Task GitHub_Redirect_SaysNothingAboutTheCredential(int status, bool anonymous, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using var page = new UnreadPage();
        RecordingCredentialSource source = anonymous ? new(ProviderCredential.Anonymous("GitHub")) : WithToken("GitHub");
        using HostedTestServices services = Services(_ =>
        {
            sent++;
            return SignIn(status, page);
        }, source);

        // Act
        WorkspaceProviderException failure = await FailedAsync(services, Read.Repository, s_gitHub, s_gitHubRepository, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.Unspecified);
        await Assert.That(source.Refusals).IsEmpty();
        await Assert.That(sent).IsEqualTo(1);
    }

    /// <summary>
    /// Keeps a 203 of GitHub a success for a read that takes any success status, such as the branch list.
    /// </summary>
    [Test]
    public async Task GitHub_NonAuthoritativeAnswer_IsReadAsASuccess(CancellationToken cancellationToken)
    {
        // Arrange
        RecordingCredentialSource source = WithToken("GitHub");
        using HostedTestServices services = Services(_ => Json(HttpStatusCode.NonAuthoritativeInformation,
            $$$"""[{"name":"main","commit":{"sha":"{{{Commit}}}"}}]"""), source);

        // Act
        HostedBranch[] branches = await services.Reader.ListBranchesAsync(s_gitHub, s_gitHubRepository, cancellationToken);

        // Assert
        await Assert.That(branches).IsEquivalentTo(new[] { new HostedBranch("refs/heads/main", Commit) }, CollectionOrdering.Matching);
        await Assert.That(source.Refusals).IsEmpty();
    }

    /// <summary>
    /// Keeps a 203 of GitHub unusable, and no refusal, for a read that requires a 200, such as the entries of a tree.
    /// </summary>
    [Test]
    public async Task GitHub_NonAuthoritativeTree_IsUnavailableWithoutAReason(CancellationToken cancellationToken)
    {
        // Arrange
        RecordingCredentialSource source = WithToken("GitHub");
        using HostedTestServices services = Services(request => request.RequestUri!.Segments[^1] == Commit
            ? Json(HttpStatusCode.OK, $$$"""{"sha":"{{{Commit}}}","tree":{"sha":"{{{Tree}}}"}}""")
            : Json(HttpStatusCode.NonAuthoritativeInformation, $$"""{"sha":"{{Tree}}","tree":[]}"""), source);

        // Act
        WorkspaceProviderException failure = await FailedAsync(services, Read.Tree, s_gitHub, s_gitHubRepository, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.Unspecified);
        await Assert.That(source.Refusals).IsEmpty();
    }

    /// <summary>
    /// Logs a sign-in answer once, by its route template and status. The address of the sign-in page and the
    /// credential do not reach the log.
    /// </summary>
    [Test]
    [Arguments(false, "answered 302: The provider refused the credential")]
    [Arguments(true, "answered 302 and is reported as hidden")]
    public async Task AzureDevOps_SignInAnswer_IsLoggedOnceWithoutItsAddress(bool anonymous, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        string? sentCredential = null;
        using var page = new UnreadPage();
        var log = new DesignerProviderTests.CapturedProviderLog();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            sentCredential = request.Headers.Authorization?.Parameter;
            return SignIn(302, page);
        }), anonymous ? new RecordingCredentialSource(ProviderCredential.Anonymous("AzureDevOps")) : WithToken("AzureDevOps"), log);

        // Act
        await FailedAsync(services, Read.Tree, s_ado, s_adoRepository, cancellationToken);

        // Assert
        await Assert.That(log.Messages).HasSingleItem();
        string entry = string.Join('\n', log.Messages);
        await Assert.That(entry).Contains("/{organization}/_apis/git/repositories/{id}/items", StringComparison.Ordinal);
        await Assert.That(entry).Contains(expected, StringComparison.Ordinal);
        await Assert.That(entry).DoesNotContain("sign-in.example", StringComparison.Ordinal);
        await Assert.That(sentCredential).IsEqualTo(anonymous ? null : EncodedToken);
        await Assert.That(entry).DoesNotContain(Token, StringComparison.Ordinal);
        await Assert.That(entry).DoesNotContain(EncodedToken, StringComparison.Ordinal);
    }

    private static async Task<WorkspaceProviderException> FailedAsync(HostedTestServices services, Read read,
        WorkspaceProviderConnection connection, ResolvedHostedRepository repository, CancellationToken cancellationToken)
    {
        await Assert.That(GitObjectId.TryParse(Commit, out GitObjectId? commit)).IsTrue();
        Func<Task> act = read switch
        {
            Read.Repository => () => services.Reader.ResolveByIdAsync(connection, repository.Identity.NativeRepositoryId, cancellationToken),
            Read.Tree => () => services.Reader.ReadTreeAsync(connection, repository, Commit,
                new HostedTreeRequest("", Recursive: true, 1024), cancellationToken),
            Read.Branches => () => services.Reader.ListBranchesAsync(connection, repository, cancellationToken),
            Read.Commit => () => services.Reader.VerifyCommitAsync(connection, repository.Identity.NativeRepositoryId, commit!, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(read))
        };
        return (await Assert.That(act).ThrowsExactly<WorkspaceProviderException>())!;
    }

    private static HostedTestServices Services(Func<HttpRequestMessage, HttpResponseMessage> respond, IProviderCredentials credentials) =>
        new(new DesignerProviderTests.CallbackHandler(respond), credentials);

    private static RecordingCredentialSource WithToken(string provider) =>
        new(ProviderCredential.Installation(provider, Token));

    private static HttpResponseMessage SignIn(int status, UnreadPage page)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status) { Content = page };
        response.Headers.Location = new Uri(SignInAddress);
        return response;
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    /// <summary>
    /// Stands in for the HTML of a sign-in page and counts how often it is read.
    /// </summary>
    private sealed class UnreadPage : HttpContent
    {
        internal int Reads { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            Reads++;
            return stream.WriteAsync("<html>Sign in</html>"u8.ToArray()).AsTask();
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
