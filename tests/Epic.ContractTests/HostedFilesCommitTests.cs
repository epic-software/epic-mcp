using System.Net;
using System.Text;
using Epic.Testing;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests;

/// <summary>
/// Verifies which commit a caller may pass to read files, and that a refused one reaches neither the credential
/// source nor a provider.
/// </summary>
public sealed class HostedFilesCommitTests
{
    private const string Token = "workspace-fixture";
    private const string Commit = "abcdefabcdefabcdefabcdefabcdefabcdefabcd";
    private const string UppercaseCommit = "ABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCD";
    private const string Tree = "2222222222222222222222222222222222222222";
    private const string Blob = "3333333333333333333333333333333333333333";
    private const string LastChange = "4444444444444444444444444444444444444444";
    private const string GitHubRoot = "https://api.github.com/repositories/42";
    private const string AdoId = "10000000-0000-0000-0000-000000000001";
    private const string AdoRoot = "https://dev.azure.com/approved/_apis/git/repositories/" + AdoId;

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
    /// Refuses a commit that would steer the read to another route or add to its query, and one that is no full
    /// object ID, before a credential is asked for and before anything is sent. The message repeats no value.
    /// </summary>
    [Test]
    [MatrixDataSource]
    public async Task ReadFiles_AtACommitThatIsNoFullId_IsRefusedBeforeAnythingIsAsked(
        [Matrix("GitHub", "AzureDevOps")] string provider,
        [Matrix("../../../../user", "x&versionDescriptor.versionType=branch", "x?per_page=1#", "main", "abcdefa", "", null,
            Commit + " ", Commit + "a", "abcdefabcdefabcdefabcdefabcdefabcdefabcg")] string? commit,
        CancellationToken cancellationToken)
    {
        // Arrange
        int asked = 0;
        var sent = new List<string>();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            sent.Add(request.RequestUri!.AbsoluteUri);
            return Json("{}");
        }), new FixedProviderCredentials(() =>
        {
            asked++;
            return Token;
        }));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =
            provider == "GitHub" ? (s_gitHub, s_gitHubRepository) : (s_ado, s_adoRepository);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ReadFilesAsync(connection, repository, commit!, [new("README.md", 64)], cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(failure.Message).IsEqualTo("Use the full ID of the commit to read files from.");
        await Assert.That(asked).IsEqualTo(0);
        await Assert.That(sent).IsEmpty();
    }

    /// <summary>
    /// Reads a GitHub file at a full commit ID. An ID in upper case names the same commit and is sent in lower case.
    /// </summary>
    [Test]
    [Arguments(Commit)]
    [Arguments(UppercaseCommit)]
    public async Task GitHub_ReadFiles_AtAFullId_ReadsThatCommit(string commit, CancellationToken cancellationToken)
    {
        // Arrange
        var sent = new List<string>();
        using HostedTestServices services = Answering(sent, address => address switch
        {
            GitHubRoot + "/git/commits/" + Commit => Json($$$"""{"sha":"{{{Commit}}}","tree":{"sha":"{{{Tree}}}"}}"""),
            GitHubRoot + "/git/trees/" + Tree =>
                Json($$$"""{"sha":"{{{Tree}}}","tree":[{"path":"README.md","type":"blob","mode":"100644","sha":"{{{Blob}}}"}]}"""),
            GitHubRoot + "/git/blobs/" + Blob => Content(),
            _ => Json($$$"""[{"sha":"{{{LastChange}}}"}]""")
        });

        // Act
        HostedFile[] files = await services.Reader.ReadFilesAsync(s_gitHub, s_gitHubRepository, commit, [new("README.md", 64)], cancellationToken);

        // Assert
        await Assert.That(files).HasSingleItem();
        await Assert.That(Encoding.UTF8.GetString(files[0].Content)).IsEqualTo("fixture");
        await Assert.That(files[0].LastChangedCommit).IsEqualTo(LastChange);
        await Assert.That(sent).IsEquivalentTo(new[]
        {
            GitHubRoot + "/git/commits/" + Commit,
            GitHubRoot + "/git/trees/" + Tree,
            GitHubRoot + "/git/blobs/" + Blob,
            GitHubRoot + "/commits?sha=" + Commit + "&path=README.md&per_page=1"
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reads an Azure DevOps file at a full commit ID, in either case as on GitHub.
    /// </summary>
    [Test]
    [Arguments(Commit)]
    [Arguments(UppercaseCommit)]
    public async Task AzureDevOps_ReadFiles_AtAFullId_ReadsThatCommit(string commit, CancellationToken cancellationToken)
    {
        // Arrange
        const string Item = AdoRoot + "/items?api-version=7.1&path=%2FREADME.md&versionDescriptor.version=" + Commit
            + "&versionDescriptor.versionType=commit";
        const string File = AdoRoot + "/blobs/" + Blob + "?api-version=7.1&resolveLfs=false";
        var sent = new List<string>();
        using HostedTestServices services = Answering(sent, address => address switch
        {
            Item => Json($$$"""{"path":"/README.md","gitObjectType":"blob","objectId":"{{{Blob}}}"}"""),
            File => Content(),
            _ => Json($$$"""{"value":[{"commitId":"{{{LastChange}}}"}]}""")
        });

        // Act
        HostedFile[] files = await services.Reader.ReadFilesAsync(s_ado, s_adoRepository, commit, [new("README.md", 64)], cancellationToken);

        // Assert
        await Assert.That(files).HasSingleItem();
        await Assert.That(Encoding.UTF8.GetString(files[0].Content)).IsEqualTo("fixture");
        await Assert.That(files[0].LastChangedCommit).IsEqualTo(LastChange);
        await Assert.That(sent).IsEquivalentTo(new[]
        {
            Item,
            File,
            AdoRoot + "/commits?api-version=7.1&searchCriteria.itemPath=%2FREADME.md&searchCriteria.itemVersion.version=" + Commit
                + "&searchCriteria.itemVersion.versionType=commit&searchCriteria.historyMode=simplifiedHistory&$top=1"
        }, CollectionOrdering.Matching);
    }

    private static HostedTestServices Answering(List<string> sent, Func<string, HttpResponseMessage> answer) =>
        new(new DesignerProviderTests.CallbackHandler(request =>
        {
            string address = request.RequestUri!.AbsoluteUri;
            sent.Add(address);
            return answer(address);
        }), new FixedProviderCredentials(() => Token));

    private static HttpResponseMessage Content() => new(HttpStatusCode.OK) { Content = new ByteArrayContent("fixture"u8.ToArray()) };

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };
}
