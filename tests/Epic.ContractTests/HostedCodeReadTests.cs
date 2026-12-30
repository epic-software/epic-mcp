using System.Globalization;
using System.Net;
using System.Text;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;

namespace Epic.ContractTests;

/// <summary>
/// Verifies the branch list and the tree read of a hosted repository against in-memory provider endpoints:
/// what is asked of each provider, with which credential, and what comes back or is refused.
/// </summary>
public sealed class HostedCodeReadTests
{
    private const string Token = "workspace-fixture";
    private const string Commit = "1111111111111111111111111111111111111111";
    private const string Tree = "2222222222222222222222222222222222222222";
    private const string Readme = "3333333333333333333333333333333333333333";
    private const string Script = "4444444444444444444444444444444444444444";
    private const string Docs = "5555555555555555555555555555555555555555";
    private const string Link = "6666666666666666666666666666666666666666";
    private const string Pinned = "7777777777777777777777777777777777777777";
    private const string Source = "8888888888888888888888888888888888888888";
    private const string App = "9999999999999999999999999999999999999999";
    private const string Program = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Other = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string UppercaseCommit = "ABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCD";
    private const string LowercaseCommit = "abcdefabcdefabcdefabcdefabcdefabcdefabcd";
    private const string GitHubRoot = "https://api.github.com/repositories/42";
    private const string AdoId = "10000000-0000-0000-0000-000000000001";
    private const string AdoRoot = "https://dev.azure.com/approved/_apis/git/repositories/" + AdoId;
    private const string AdoVersion = "&versionDescriptor.version=" + Commit + "&versionDescriptor.versionType=commit";
    private const string GitHubIdentity = "\"id\":42,\"name\":\"ledger\",\"owner\":{\"login\":\"Owner\"}}";
    private const string AdoIdentity = "\"id\":\"" + AdoId + "\",\"name\":\"Ledger\",\"project\":{\"name\":\"Finance\"}}";
    private const int Megabyte = 1024 * 1024;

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
    /// Reads every page of the GitHub branches with the workspace credential, names each branch in full and
    /// keeps a branch that a later page repeats as it was first seen.
    /// </summary>
    [Test]
    public async Task GitHub_ListBranches_ReadsEveryPage_AndReturnsEachBranchOnce(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = Approved(request =>
        {
            requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Parameter));
            return Json(request.RequestUri.Query.EndsWith("page=1", StringComparison.Ordinal)
                ? GitHubBranches(Enumerable.Range(1, 100).Select(number => ("feature/" + Number(number), ObjectId(number))))
                : GitHubBranches([("feature/1", ObjectId(999)), ("main", ObjectId(101))]));
        });

        // Act
        HostedBranch[] branches = await services.Reader.ListBranchesAsync(s_gitHub, s_gitHubRepository, cancellationToken);

        // Assert
        await Assert.That(branches.Length).IsEqualTo(101);
        await Assert.That(branches[0]).IsEqualTo(new HostedBranch("refs/heads/feature/1", ObjectId(1)));
        await Assert.That(branches[^1]).IsEqualTo(new HostedBranch("refs/heads/main", ObjectId(101)));
        await Assert.That(requests).IsEquivalentTo(new (string, string?)[]
        {
            (GitHubRoot + "/branches?per_page=100&page=1", Token),
            (GitHubRoot + "/branches?per_page=100&page=2", Token)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Refuses a GitHub branch list that does not end: one with more pages than the reader follows, and one whose
    /// full pages bring no new branch.
    /// </summary>
    [Test]
    [Arguments(true, 100)]
    [Arguments(false, 2)]
    public async Task GitHub_BranchList_ThatDoesNotEnd_IsIncomplete(bool everyPageDiffers, int expectedRequests, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Approved(_ =>
        {
            int page = everyPageDiffers ? sent : 0;
            sent++;
            return Json(GitHubBranches(Enumerable.Range(1, 100).Select(number => ($"page-{Number(page)}/{Number(number)}", ObjectId(number)))));
        });

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ListBranchesAsync(s_gitHub, s_gitHubRepository, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(sent).IsEqualTo(expectedRequests);
    }

    /// <summary>
    /// Reports a later page that a provider hides as an unfinished list, and never as a repository without
    /// branches or as a repository that does not exist.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task BranchList_WhoseLaterPageIsHidden_IsIncomplete(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Approved(_ =>
        {
            if (sent++ > 0)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
            }

            HttpResponseMessage first = Json(provider == "GitHub"
                ? GitHubBranches(Enumerable.Range(1, 100).Select(number => (Number(number), ObjectId(number))))
                : $$"""{"value":[{"name":"refs/heads/main","objectId":"{{Commit}}"}]}""");
            first.Headers.Add("x-ms-continuationtoken", "next");
            return first;
        });
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ListBranchesAsync(connection, repository, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(sent).IsEqualTo(2);
    }

    /// <summary>
    /// Reports a first page that a provider hides as content that is not found, as every other hidden read.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task BranchList_WhoseFirstPageIsHidden_IsNotFound(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ListBranchesAsync(connection, repository, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.NotFound);
    }

    /// <summary>
    /// Follows the continuation of Azure DevOps, returns the branches alone and keeps a branch that a later page
    /// repeats as it was first seen.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ListBranches_FollowsTheContinuation_AndReturnsEachBranchOnce(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Address, string? Scheme)>();
        using HostedTestServices services = Approved(request =>
        {
            requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Scheme));
            if (request.RequestUri.Query.Contains("continuationToken", StringComparison.Ordinal))
            {
                return Json($$"""
                    {"value":[{"name":"refs/heads/main","objectId":"{{Other}}"},{"name":"refs/heads/release/1.0","objectId":"{{Docs}}"}]}
                    """);
            }

            HttpResponseMessage first = Json($$"""
                {"value":[{"name":"refs/heads/main","objectId":"{{Commit}}"},{"name":"refs/tags/v1","objectId":"{{Tree}}"}]}
                """);
            first.Headers.Add("x-ms-continuationtoken", "next page");
            return first;
        });

        // Act
        HostedBranch[] branches = await services.Reader.ListBranchesAsync(s_ado, s_adoRepository, cancellationToken);

        // Assert
        await Assert.That(branches).IsEquivalentTo(new[]
        {
            new HostedBranch("refs/heads/main", Commit),
            new HostedBranch("refs/heads/release/1.0", Docs)
        }, CollectionOrdering.Matching);
        await Assert.That(requests).IsEquivalentTo(new (string, string?)[]
        {
            (AdoRoot + "/refs?api-version=7.1&filter=heads%2F&$top=1000", "Basic"),
            (AdoRoot + "/refs?api-version=7.1&filter=heads%2F&$top=1000&continuationToken=next%20page", "Basic")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Refuses an Azure DevOps branch list with more pages than the reader follows.
    /// </summary>
    [Test]
    public async Task AzureDevOps_BranchList_LongerThanTheReaderFollows_IsIncomplete(CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Approved(_ =>
        {
            sent++;
            HttpResponseMessage page = Json($$"""{"value":[{"name":"refs/heads/branch-{{Number(sent)}}","objectId":"{{Commit}}"}]}""");
            page.Headers.Add("x-ms-continuationtoken", "page-" + Number(sent));
            return page;
        });

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ListBranchesAsync(s_ado, s_adoRepository, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(sent).IsEqualTo(8);
    }

    /// <summary>
    /// Refuses a list with a name that Git admits for no branch, so a name a provider made up cannot steer a
    /// later read. The name is written as it stands in the JSON of the provider.
    /// </summary>
    [Test]
    [Arguments("GitHub", "../x")]
    [Arguments("GitHub", "a/../b")]
    [Arguments("GitHub", "a//b")]
    [Arguments("GitHub", ".hidden")]
    [Arguments("GitHub", "a b")]
    [Arguments("GitHub", "a\\\\b")]
    [Arguments("GitHub", "a\\tb")]
    [Arguments("GitHub", "\\ud800")]
    [Arguments("GitHub", "release.lock")]
    [Arguments("GitHub", "release.lock/1")]
    [Arguments("GitHub", "release.")]
    [Arguments("GitHub", "release@{1}")]
    [Arguments("AzureDevOps", "")]
    [Arguments("AzureDevOps", "a/../b")]
    [Arguments("AzureDevOps", "trailing/")]
    public async Task BranchList_WithANameGitDoesNotAdmit_IsInvalidMetadata(string provider, string name, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(_ => Json(provider == "GitHub"
            ? GitHubBranches([("main", Commit), (name, Other)])
            : $$"""{"value":[{"name":"refs/heads/main","objectId":"{{Commit}}"},{"name":"refs/heads/{{name}}","objectId":"{{Other}}"}]}"""));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ListBranchesAsync(connection, repository, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Passes on names that Git can hold, however unusual: a dot inside a component, an at sign, a character
    /// outside ASCII and a control character of the second range, which Git does not refuse.
    /// </summary>
    [Test]
    public async Task BranchList_WithUnusualNamesGitCanHold_ReturnsThem(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(_ => Json($$"""
            {"value":[
            {"name":"refs/heads/feature/a.b-c_d","objectId":"{{Commit}}"},
            {"name":"refs/heads/@","objectId":"{{Tree}}"},
            {"name":"refs/heads/caf\u00e9/\u0085","objectId":"{{Docs}}"}]}
            """));

        // Act
        HostedBranch[] branches = await services.Reader.ListBranchesAsync(s_ado, s_adoRepository, cancellationToken);

        // Assert
        await Assert.That(branches).IsEquivalentTo(new[]
        {
            new HostedBranch("refs/heads/feature/a.b-c_d", Commit),
            new HostedBranch("refs/heads/@", Tree),
            new HostedBranch("refs/heads/caf\u00e9/\u0085", Docs)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reads every level of a GitHub tree through the pinned commit and tells a file, a folder, a symbolic link
    /// and a submodule apart.
    /// </summary>
    [Test]
    public async Task GitHub_ReadTree_EveryLevel_ReturnsEachEntryWithItsKindAndSize(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = Approved(request =>
        {
            requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Parameter));
            return request.RequestUri.AbsolutePath.EndsWith("/git/commits/" + Commit, StringComparison.Ordinal)
                ? Json(GitHubCommit(Commit, Tree))
                : Json($$"""
                    {"sha":"{{Tree}}","truncated":false,"tree":[
                    {"path":"README.md","mode":"100644","type":"blob","sha":"{{Readme}}","size":12},
                    {"path":"build.sh","mode":"100755","type":"blob","sha":"{{Script}}","size":34},
                    {"path":"docs","mode":"040000","type":"tree","sha":"{{Docs}}"},
                    {"path":"docs/latest","mode":"120000","type":"blob","sha":"{{Link}}","size":9},
                    {"path":"vendor/lib","mode":"160000","type":"commit","sha":"{{Pinned}}"}]}
                    """);
        });

        // Act
        HostedTree tree = await services.Reader.ReadTreeAsync(s_gitHub, s_gitHubRepository, Commit,
            new HostedTreeRequest("", Recursive: true, Megabyte), cancellationToken);

        // Assert
        await Assert.That(tree.IsComplete).IsTrue();
        await Assert.That(tree.Entries).IsEquivalentTo(new[]
        {
            new HostedTreeEntry("README.md", HostedTreeEntryKind.File, Readme, 12),
            new HostedTreeEntry("build.sh", HostedTreeEntryKind.File, Script, 34),
            new HostedTreeEntry("docs", HostedTreeEntryKind.Folder, Docs, null),
            new HostedTreeEntry("docs/latest", HostedTreeEntryKind.SymbolicLink, Link, 9),
            new HostedTreeEntry("vendor/lib", HostedTreeEntryKind.Submodule, Pinned, null)
        }, CollectionOrdering.Matching);
        await Assert.That(requests).IsEquivalentTo(new (string, string?)[]
        {
            (GitHubRoot + "/git/commits/" + Commit, Token),
            (GitHubRoot + "/git/trees/" + Tree + "?recursive=1", Token)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Walks down to a GitHub folder one tree at a time, reads one level of it and returns paths from the root.
    /// </summary>
    [Test]
    public async Task GitHub_ReadTree_OfOneFolder_WalksToIt_AndReturnsPathsFromTheRoot(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = Approved(request =>
        {
            requests.Add((request.RequestUri!.PathAndQuery, request.Headers.Authorization?.Parameter));
            return request.RequestUri.Segments[^1] switch
            {
                Commit => Json(GitHubCommit(Commit, Tree)),
                Tree => Json($$"""{"sha":"{{Tree}}","tree":[{"path":"src","mode":"040000","type":"tree","sha":"{{Source}}"}]}"""),
                Source => Json($$"""{"sha":"{{Source}}","tree":[{"path":"app","mode":"040000","type":"tree","sha":"{{App}}"}]}"""),
                _ => Json($$"""{"sha":"{{App}}","tree":[{"path":"Program.cs","mode":"100644","type":"blob","sha":"{{Program}}","size":56}]}""")
            };
        });

        // Act
        HostedTree tree = await services.Reader.ReadTreeAsync(s_gitHub, s_gitHubRepository, Commit,
            new HostedTreeRequest("src/app", Recursive: false, Megabyte), cancellationToken);

        // Assert
        await Assert.That(tree).IsEquivalentTo(new HostedTree([new("src/app/Program.cs", HostedTreeEntryKind.File, Program, 56)], IsComplete: true));
        await Assert.That(requests).IsEquivalentTo(new (string, string?)[]
        {
            ("/repositories/42/git/commits/" + Commit, Token),
            ("/repositories/42/git/trees/" + Tree, Token),
            ("/repositories/42/git/trees/" + Source, Token),
            ("/repositories/42/git/trees/" + App, Token)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reads every level below a GitHub folder: one level for each folder on the way, every level for the folder.
    /// </summary>
    [Test]
    public async Task GitHub_ReadTree_OfOneFolder_EveryLevel_ReadsOnlyThatFolderWithEveryLevel(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<string>();
        using HostedTestServices services = Approved(request =>
        {
            requests.Add(request.RequestUri!.PathAndQuery);
            return request.RequestUri.Segments[^1] switch
            {
                Commit => Json(GitHubCommit(Commit, Tree)),
                Tree => Json($$"""{"sha":"{{Tree}}","tree":[{"path":"src","mode":"040000","type":"tree","sha":"{{Source}}"}]}"""),
                _ => Json($$"""
                    {"sha":"{{Source}}","tree":[
                    {"path":"app","mode":"040000","type":"tree","sha":"{{App}}"},
                    {"path":"app/Program.cs","mode":"100644","type":"blob","sha":"{{Program}}","size":56}]}
                    """)
            };
        });

        // Act
        HostedTree tree = await services.Reader.ReadTreeAsync(s_gitHub, s_gitHubRepository, Commit,
            new HostedTreeRequest("src", Recursive: true, Megabyte), cancellationToken);

        // Assert
        await Assert.That(tree.Entries).IsEquivalentTo(new[]
        {
            new HostedTreeEntry("src/app", HostedTreeEntryKind.Folder, App, null),
            new HostedTreeEntry("src/app/Program.cs", HostedTreeEntryKind.File, Program, 56)
        }, CollectionOrdering.Matching);
        await Assert.That(requests).IsEquivalentTo(new[]
        {
            "/repositories/42/git/commits/" + Commit,
            "/repositories/42/git/trees/" + Tree,
            "/repositories/42/git/trees/" + Source + "?recursive=1"
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Returns a tree that GitHub cut short with what it holds, marked as incomplete.
    /// </summary>
    [Test]
    public async Task GitHub_ReadTree_ThatGitHubCutShort_IsMarkedIncomplete(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(request => request.RequestUri!.Segments[^1] == Commit
            ? Json(GitHubCommit(Commit, Tree))
            : Json($$"""{"sha":"{{Tree}}","truncated":true,"tree":[{"path":"README.md","mode":"100644","type":"blob","sha":"{{Readme}}","size":12}]}"""));

        // Act
        HostedTree tree = await services.Reader.ReadTreeAsync(s_gitHub, s_gitHubRepository, Commit,
            new HostedTreeRequest("", Recursive: true, Megabyte), cancellationToken);

        // Assert
        await Assert.That(tree.IsComplete).IsFalse();
        await Assert.That(tree.Entries).IsEquivalentTo(new[]
        {
            new HostedTreeEntry("README.md", HostedTreeEntryKind.File, Readme, 12)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Fails when GitHub cut short a folder on the way: the folder that was asked for may be in the part that
    /// is missing, so its absence proves nothing.
    /// </summary>
    [Test]
    public async Task GitHub_ReadTree_BelowAFolderThatGitHubCutShort_IsUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Approved(request =>
        {
            sent++;
            return request.RequestUri!.Segments[^1] == Commit
                ? Json(GitHubCommit(Commit, Tree))
                : Json($$"""{"sha":"{{Tree}}","truncated":true,"tree":[]}""");
        });

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(s_gitHub, s_gitHubRepository, Commit,
            new HostedTreeRequest("src", Recursive: false, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(sent).IsEqualTo(2);
    }

    /// <summary>
    /// Refuses a GitHub path that names a file, or nothing, as a request that cannot be served.
    /// </summary>
    [Test]
    [Arguments("README.md")]
    [Arguments("missing")]
    public async Task GitHub_ReadTree_OfAPathThatIsNoFolder_IsAnInvalidRequest(string path, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(request => request.RequestUri!.Segments[^1] == Commit
            ? Json(GitHubCommit(Commit, Tree))
            : Json($$"""{"sha":"{{Tree}}","tree":[{"path":"README.md","mode":"100644","type":"blob","sha":"{{Readme}}","size":12}]}"""));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(s_gitHub, s_gitHubRepository, Commit,
            new HostedTreeRequest(path, Recursive: false, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
    }

    /// <summary>
    /// Refuses a GitHub answer that names another commit or another tree than the one that was asked for: the
    /// commit, a folder on the way, and the folder itself.
    /// </summary>
    [Test]
    [Arguments(Other, Tree, Source)]
    [Arguments(Commit, Other, Source)]
    [Arguments(Commit, Tree, Other)]
    public async Task GitHub_ReadTree_WhoseAnswerNamesAnotherObject_IsUnavailable(string answeredCommit, string answeredRoot, string answeredFolder,
        CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(request => request.RequestUri!.Segments[^1] switch
        {
            Commit => Json(GitHubCommit(answeredCommit, Tree)),
            Tree => Json($$"""{"sha":"{{answeredRoot}}","tree":[{"path":"src","mode":"040000","type":"tree","sha":"{{Source}}"}]}"""),
            _ => Json($$"""{"sha":"{{answeredFolder}}","tree":[]}""")
        });

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(s_gitHub, s_gitHubRepository, Commit,
            new HostedTreeRequest("src", Recursive: true, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
    }

    /// <summary>
    /// Reads every level of an Azure DevOps folder in one request, leaves the folder itself out and states no size.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ReadTree_EveryLevel_ReturnsEachEntryWithItsKind_AndNoSize(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Address, string? Scheme)>();
        using HostedTestServices services = Approved(request =>
        {
            requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Scheme));
            return Json($$"""
                {"count":5,"value":[
                {"path":"/","gitObjectType":"tree","objectId":"{{Tree}}","isFolder":true},
                {"path":"/README.md","gitObjectType":"blob","objectId":"{{Readme}}"},
                {"path":"/docs","gitObjectType":"tree","objectId":"{{Docs}}","isFolder":true},
                {"path":"/docs/latest","gitObjectType":"blob","objectId":"{{Link}}","isSymLink":true},
                {"path":"/vendor/lib","gitObjectType":"commit","objectId":"{{Pinned}}"}]}
                """);
        });

        // Act
        HostedTree tree = await services.Reader.ReadTreeAsync(s_ado, s_adoRepository, Commit,
            new HostedTreeRequest("", Recursive: true, Megabyte), cancellationToken);

        // Assert
        await Assert.That(tree.IsComplete).IsTrue();
        await Assert.That(tree.Entries).IsEquivalentTo(new[]
        {
            new HostedTreeEntry("README.md", HostedTreeEntryKind.File, Readme, null),
            new HostedTreeEntry("docs", HostedTreeEntryKind.Folder, Docs, null),
            new HostedTreeEntry("docs/latest", HostedTreeEntryKind.SymbolicLink, Link, null),
            new HostedTreeEntry("vendor/lib", HostedTreeEntryKind.Submodule, Pinned, null)
        }, CollectionOrdering.Matching);
        await Assert.That(requests).IsEquivalentTo(new (string, string?)[]
        {
            (AdoRoot + "/items?api-version=7.1&scopePath=%2F&recursionLevel=full" + AdoVersion, "Basic")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Asks Azure DevOps for one level below a folder and returns paths from the root.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ReadTree_OfOneFolder_AsksForOneLevelBelowIt(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<string>();
        using HostedTestServices services = Approved(request =>
        {
            requests.Add(request.RequestUri!.AbsoluteUri);
            return Json($$"""
                {"value":[
                {"path":"/src/app","gitObjectType":"tree","objectId":"{{App}}","isFolder":true},
                {"path":"/src/app/Program.cs","gitObjectType":"blob","objectId":"{{Program}}"}]}
                """);
        });

        // Act
        HostedTree tree = await services.Reader.ReadTreeAsync(s_ado, s_adoRepository, Commit,
            new HostedTreeRequest("src/app", Recursive: false, Megabyte), cancellationToken);

        // Assert
        await Assert.That(tree).IsEquivalentTo(new HostedTree([new("src/app/Program.cs", HostedTreeEntryKind.File, Program, null)], IsComplete: true));
        await Assert.That(requests).IsEquivalentTo(new[]
        {
            AdoRoot + "/items?api-version=7.1&scopePath=%2Fsrc%2Fapp&recursionLevel=oneLevel" + AdoVersion
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Refuses an Azure DevOps path that names a file as a request that cannot be served.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ReadTree_OfAFile_IsAnInvalidRequest(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(_ =>
            Json($$"""{"value":[{"path":"/README.md","gitObjectType":"blob","objectId":"{{Readme}}"}]}"""));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(s_ado, s_adoRepository, Commit,
            new HostedTreeRequest("README.md", Recursive: false, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
    }

    /// <summary>
    /// Refuses an Azure DevOps path that differs in case from the folder the commit holds. Azure DevOps finds
    /// the folder all the same and answers with its own spelling, which Git counts as another path.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ReadTree_OfAFolderInAnotherCase_IsAnInvalidRequest(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(_ => Json($$"""
            {"value":[
            {"path":"/Source/App","gitObjectType":"tree","objectId":"{{App}}","isFolder":true},
            {"path":"/Source/App/Program.cs","gitObjectType":"blob","objectId":"{{Program}}"}]}
            """));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(s_ado, s_adoRepository, Commit,
            new HostedTreeRequest("source/app", Recursive: true, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
    }

    /// <summary>
    /// Refuses an Azure DevOps answer that holds an entry outside the folder, a sibling with the same start and
    /// the folder once more in another case included.
    /// </summary>
    [Test]
    [Arguments("/other/Program.cs")]
    [Arguments("/src/apps/Program.cs")]
    [Arguments("/src")]
    [Arguments("/Src/App")]
    public async Task AzureDevOps_ReadTree_WithAnEntryOutsideItsFolder_IsInvalidMetadata(string answeredEntry, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(_ => Json($$"""
            {"value":[
            {"path":"/src/app","gitObjectType":"tree","objectId":"{{App}}","isFolder":true},
            {"path":"{{answeredEntry}}","gitObjectType":"blob","objectId":"{{Program}}"}]}
            """));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(s_ado, s_adoRepository, Commit,
            new HostedTreeRequest("src/app", Recursive: true, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Refuses an Azure DevOps answer that leaves out the folder that was asked for: without it nothing shows
    /// that the path names a folder.
    /// </summary>
    [Test]
    [Arguments("")]
    [Arguments("{\"path\":\"/src/Program.cs\",\"gitObjectType\":\"blob\",\"objectId\":\"" + Program + "\"}")]
    public async Task AzureDevOps_ReadTree_WithoutItsFolder_IsInvalidMetadata(string answeredItems, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(_ => Json("{\"value\":[" + answeredItems + "]}"));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(s_ado, s_adoRepository, Commit,
            new HostedTreeRequest("src", Recursive: true, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Refuses a tree with an entry of a kind the reader does not know, and does not pass it on as a file.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task ReadTree_WithAnEntryOfAnUnknownKind_IsInvalidMetadata(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(request => request.RequestUri!.Segments[^1] == Commit
            ? Json(GitHubCommit(Commit, Tree))
            : Json(provider == "GitHub"
                ? $$"""{"sha":"{{Tree}}","tree":[{"path":"v1","mode":"100644","type":"tag","sha":"{{Readme}}"}]}"""
                : $$"""{"value":[{"path":"/","gitObjectType":"tree","objectId":"{{Tree}}"},{"path":"/v1","gitObjectType":"tag","objectId":"{{Readme}}"}]}"""));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(connection, repository, Commit,
            new HostedTreeRequest("", Recursive: true, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Refuses a tree with an entry whose path is no path below the folder at the depth that was asked for. The
    /// path is written as it stands in the JSON of the provider, from the root of the repository.
    /// </summary>
    [Test]
    [Arguments("GitHub", true, "../x")]
    [Arguments("GitHub", true, "a/../b")]
    [Arguments("GitHub", true, "/a")]
    [Arguments("GitHub", true, "a//b")]
    [Arguments("GitHub", true, "a/./b")]
    [Arguments("GitHub", true, "a/")]
    [Arguments("GitHub", true, "\\ud800")]
    [Arguments("GitHub", false, "a/b")]
    [Arguments("AzureDevOps", true, "a/../b")]
    [Arguments("AzureDevOps", true, "a//b")]
    [Arguments("AzureDevOps", true, "a/")]
    [Arguments("AzureDevOps", true, "\\ud800")]
    [Arguments("AzureDevOps", false, "a/b")]
    public async Task ReadTree_WithAnEntryThatIsNoPathBelowTheFolder_IsInvalidMetadata(string provider, bool recursive, string entryPath,
        CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(request => request.RequestUri!.Segments[^1] == Commit
            ? Json(GitHubCommit(Commit, Tree))
            : Json(provider == "GitHub"
                ? $$"""{"sha":"{{Tree}}","tree":[{"path":"{{entryPath}}","mode":"100644","type":"blob","sha":"{{Readme}}"}]}"""
                : $$"""{"value":[{"path":"/","gitObjectType":"tree","objectId":"{{Tree}}"},{"path":"/{{entryPath}}","gitObjectType":"blob","objectId":"{{Readme}}"}]}"""));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(connection, repository, Commit,
            new HostedTreeRequest("", recursive, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Refuses a tree that names one path twice, with two different objects.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task ReadTree_WithAnEntryTwice_IsInvalidMetadata(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(request => request.RequestUri!.Segments[^1] == Commit
            ? Json(GitHubCommit(Commit, Tree))
            : Json(provider == "GitHub"
                ? $$"""
                    {"sha":"{{Tree}}","tree":[
                    {"path":"README.md","mode":"100644","type":"blob","sha":"{{Readme}}"},
                    {"path":"README.md","mode":"100644","type":"blob","sha":"{{Other}}"}]}
                    """
                : $$"""
                    {"value":[
                    {"path":"/","gitObjectType":"tree","objectId":"{{Tree}}"},
                    {"path":"/README.md","gitObjectType":"blob","objectId":"{{Readme}}"},
                    {"path":"/README.md","gitObjectType":"blob","objectId":"{{Other}}"}]}
                    """));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(connection, repository, Commit,
            new HostedTreeRequest("", Recursive: true, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Passes on a name with a character Git allows in a file name, a backslash and a control character included.
    /// </summary>
    [Test]
    public async Task ReadTree_WithANameGitAllows_PassesItOnAsTheProviderGaveIt(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(_ => Json($$"""
            {"value":[
            {"path":"/","gitObjectType":"tree","objectId":"{{Tree}}"},
            {"path":"/Icon\r","gitObjectType":"blob","objectId":"{{Readme}}"},
            {"path":"/a\\b ...","gitObjectType":"blob","objectId":"{{Script}}"}]}
            """));

        // Act
        HostedTree tree = await services.Reader.ReadTreeAsync(s_ado, s_adoRepository, Commit,
            new HostedTreeRequest("", Recursive: false, Megabyte), cancellationToken);

        // Assert
        await Assert.That(tree.Entries).IsEquivalentTo(new[]
        {
            new HostedTreeEntry("Icon\r", HostedTreeEntryKind.File, Readme, null),
            new HostedTreeEntry("a\\b ...", HostedTreeEntryKind.File, Script, null)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Asks for a commit in lowercase whatever case the caller wrote, and returns object IDs in lowercase
    /// whatever case the provider wrote.
    /// </summary>
    [Test]
    public async Task ReadTree_WithUppercaseObjectIds_AsksAndAnswersInLowercase(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<string>();
        using HostedTestServices services = Approved(request =>
        {
            requests.Add(request.RequestUri!.Query);
            return Json($$"""
                {"value":[
                {"path":"/","gitObjectType":"tree","objectId":"{{Tree}}"},
                {"path":"/README.md","gitObjectType":"blob","objectId":"{{UppercaseCommit}}"}]}
                """);
        });

        // Act
        HostedTree tree = await services.Reader.ReadTreeAsync(s_ado, s_adoRepository, UppercaseCommit,
            new HostedTreeRequest("", Recursive: false, Megabyte), cancellationToken);

        // Assert
        await Assert.That(tree.Entries).IsEquivalentTo(new[]
        {
            new HostedTreeEntry("README.md", HostedTreeEntryKind.File, LowercaseCommit, null)
        }, CollectionOrdering.Matching);
        await Assert.That(requests).IsEquivalentTo(new[]
        {
            "?api-version=7.1&scopePath=%2F&recursionLevel=oneLevel&versionDescriptor.version=" + LowercaseCommit + "&versionDescriptor.versionType=commit"
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reports a tree that the provider hides as content that is not found: a commit or a repository the
    /// connection cannot see, and on Azure DevOps a folder that does not exist.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task ReadTree_ThatTheProviderHides_IsNotFound(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("""{"$id":"1","message":"TF401174: The item could not be found.","typeKey":"GitItemNotFoundException"}""")
        });
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(connection, repository, Commit,
            new HostedTreeRequest("missing", Recursive: false, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.NotFound);
    }

    /// <summary>
    /// Refuses a tree whose answer is larger than its request accepts, for both providers.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task ReadTree_LargerThanItsRequestAccepts_IsUnavailable(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        const int Limit = 256;
        string large = new('a', Limit);
        using HostedTestServices services = Approved(request => request.RequestUri!.Segments[^1] == Commit
            ? Json(GitHubCommit(Commit, Tree))
            : Json(provider == "GitHub"
                ? $$"""{"sha":"{{Tree}}","tree":[{"path":"{{large}}","mode":"100644","type":"blob","sha":"{{Readme}}"}]}"""
                : $$"""{"value":[{"path":"/","gitObjectType":"tree","objectId":"{{Tree}}"},{"path":"/{{large}}","gitObjectType":"blob","objectId":"{{Readme}}"}]}"""));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(connection, repository, Commit,
            new HostedTreeRequest("", Recursive: true, Limit), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
    }

    /// <summary>
    /// Applies the limit of the request to the entries alone: a commit and a folder on the way that are larger
    /// than a small limit are read as other metadata is.
    /// </summary>
    [Test]
    public async Task GitHub_ReadTree_WithASmallLimit_StillReadsTheCommitAndTheWayDown(CancellationToken cancellationToken)
    {
        // Arrange
        const int Limit = 256;
        string large = new('a', Limit);
        using HostedTestServices services = Approved(request => request.RequestUri!.Segments[^1] switch
        {
            Commit => Json($$$"""{"sha":"{{{Commit}}}","message":"{{{large}}}","tree":{"sha":"{{{Tree}}}"}}"""),
            Tree => Json($$"""
                {"sha":"{{Tree}}","tree":[
                {"path":"{{large}}","mode":"100644","type":"blob","sha":"{{Readme}}"},
                {"path":"src","mode":"040000","type":"tree","sha":"{{Source}}"}]}
                """),
            _ => Json($$"""{"sha":"{{Source}}","tree":[{"path":"Program.cs","mode":"100644","type":"blob","sha":"{{Program}}","size":56}]}""")
        });

        // Act
        HostedTree tree = await services.Reader.ReadTreeAsync(s_gitHub, s_gitHubRepository, Commit,
            new HostedTreeRequest("src", Recursive: false, Limit), cancellationToken);

        // Assert
        await Assert.That(tree.Entries).IsEquivalentTo(new[]
        {
            new HostedTreeEntry("src/Program.cs", HostedTreeEntryKind.File, Program, 56)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reads a tree, and a folder on the way to it, that is larger than the 4 MiB of other metadata when its
    /// request accepts that size.
    /// </summary>
    [Test]
    public async Task GitHub_ReadTree_LargerThanOtherMetadata_IsReadWithinTheLimitOfItsRequest(CancellationToken cancellationToken)
    {
        // Arrange
        const int Entries = 45_000;
        var body = new StringBuilder($$"""{"sha":"{{Tree}}","tree":[{"path":"src","mode":"040000","type":"tree","sha":"{{Tree}}"}""");
        for (int number = 1; number <= Entries; number++)
        {
            body.Append(CultureInfo.InvariantCulture,
                $$""",{"path":"generated-file-{{number}}.cs","mode":"100644","type":"blob","sha":"{{ObjectId(number)}}","size":{{number}}}""");
        }

        string answer = body.Append("]}").ToString();
        using HostedTestServices services = Approved(request => request.RequestUri!.Segments[^1] == Commit
            ? Json(GitHubCommit(Commit, Tree))
            : Json(answer));

        // Act
        HostedTree tree = await services.Reader.ReadTreeAsync(s_gitHub, s_gitHubRepository, Commit,
            new HostedTreeRequest("src", Recursive: false, 8 * Megabyte), cancellationToken);

        // Assert
        await Assert.That(Encoding.UTF8.GetByteCount(answer)).IsGreaterThan(4 * Megabyte);
        await Assert.That(tree.Entries.Length).IsEqualTo(Entries + 1);
        await Assert.That(tree.Entries[^1]).IsEqualTo(
            new HostedTreeEntry("src/generated-file-45000.cs", HostedTreeEntryKind.File, ObjectId(Entries), Entries));
    }

    /// <summary>
    /// Refuses a tree answer that is not a plain success, such as a sign-in page that is served with another status.
    /// </summary>
    [Test]
    public async Task ReadTree_AnsweredWithAnotherStatusThanOk_IsUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(_ => new HttpResponseMessage(HttpStatusCode.NonAuthoritativeInformation)
        {
            Content = new StringContent($$"""{"value":[{"path":"/","gitObjectType":"tree","objectId":"{{Tree}}"}]}""", Encoding.UTF8, "application/json")
        });

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(s_ado, s_adoRepository, Commit,
            new HostedTreeRequest("", Recursive: true, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
    }

    /// <summary>
    /// Refuses a commit that is not a full ID, a path that could leave the repository and a size limit outside
    /// its range, before a credential is read or anything is sent.
    /// </summary>
    [Test]
    [Arguments("1111111", "", Megabyte)]
    [Arguments(Commit + "/..", "", Megabyte)]
    [Arguments(Commit, null, Megabyte)]
    [Arguments(Commit, ".", Megabyte)]
    [Arguments(Commit, "..", Megabyte)]
    [Arguments(Commit, "src/../..", Megabyte)]
    [Arguments(Commit, "/src", Megabyte)]
    [Arguments(Commit, "src/", Megabyte)]
    [Arguments(Commit, "src//app", Megabyte)]
    [Arguments(Commit, "src/./app", Megabyte)]
    [Arguments(Commit, "src\\app", Megabyte)]
    [Arguments(Commit, "src\n/app", Megabyte)]
    [Arguments(Commit, "", 0)]
    [Arguments(Commit, "", -1)]
    [Arguments(Commit, "", (64 * Megabyte) + 1)]
    public async Task ReadTree_RequestThatCannotBeServed_IsRefusedBeforeAnythingIsSent(string commit, string? path, int sizeLimit,
        CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = RefusingEveryUse();

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(s_gitHub, s_gitHubRepository, commit,
            new HostedTreeRequest(path!, Recursive: true, sizeLimit), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
    }

    /// <summary>
    /// Refuses a folder path of more than 4,096 characters before a credential is read or anything is sent.
    /// </summary>
    [Test]
    public async Task ReadTree_PathLongerThanItsBound_IsRefusedBeforeAnythingIsSent(CancellationToken cancellationToken)
    {
        // Arrange
        string path = string.Join('/', Enumerable.Repeat("a", 2049));
        using HostedTestServices services = RefusingEveryUse();

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(s_ado, s_adoRepository, Commit,
            new HostedTreeRequest(path, Recursive: false, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(path.Length).IsEqualTo(4097);
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
    }

    /// <summary>
    /// Reads a folder whose path and size limit are exactly at their bounds.
    /// </summary>
    [Test]
    public async Task ReadTree_AtTheBoundsOfItsRequest_IsRead(CancellationToken cancellationToken)
    {
        // Arrange
        string path = string.Join('/', Enumerable.Repeat("a", 2048)) + "b";
        using HostedTestServices services = Approved(_ =>
            Json($$"""{"value":[{"path":"/{{path}}","gitObjectType":"tree","objectId":"{{Tree}}"}]}"""));

        // Act
        HostedTree tree = await services.Reader.ReadTreeAsync(s_ado, s_adoRepository, Commit,
            new HostedTreeRequest(path, Recursive: false, 64 * Megabyte), cancellationToken);

        // Assert
        await Assert.That(path.Length).IsEqualTo(4096);
        await Assert.That(tree).IsEquivalentTo(new HostedTree([], IsComplete: true));
    }

    /// <summary>
    /// Logs a failed GitHub tree read once, by its route template and status: no token, no object ID and no
    /// query reach the log.
    /// </summary>
    [Test]
    public async Task GitHub_ReadTree_ThatFails_IsLoggedByItsRouteTemplateAlone(CancellationToken cancellationToken)
    {
        // Arrange
        var log = new DesignerProviderTests.CapturedProviderLog();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
            request.RequestUri!.Segments[^1] == Commit
                ? Json(GitHubCommit(Commit, Tree))
                : new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") }), Credentials(), log);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(s_gitHub, s_gitHubRepository, Commit,
            new HostedTreeRequest("", Recursive: true, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(log.Messages).HasSingleItem();
        string entry = string.Join('\n', log.Messages);
        await Assert.That(entry).Contains("/repositories/{id}/git/trees/{sha}", StringComparison.Ordinal);
        await Assert.That(entry).Contains("500", StringComparison.Ordinal);
        await Assert.That(entry).DoesNotContain(Token, StringComparison.Ordinal);
        await Assert.That(entry).DoesNotContain(Tree, StringComparison.Ordinal);
        await Assert.That(entry).DoesNotContain("recursive", StringComparison.Ordinal);
    }

    /// <summary>
    /// Logs a failed Azure DevOps tree read once, by its route template and status: no credential, no commit and
    /// no folder reach the log.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ReadTree_ThatFails_IsLoggedByItsRouteTemplateAlone(CancellationToken cancellationToken)
    {
        // Arrange
        const string Folder = "secret-folder";
        string? sentCredential = null;
        var log = new DesignerProviderTests.CapturedProviderLog();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            sentCredential = request.Headers.Authorization?.Parameter;
            return new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") };
        }), Credentials(), log);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadTreeAsync(s_ado, s_adoRepository, Commit,
            new HostedTreeRequest(Folder, Recursive: true, Megabyte), cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(log.Messages).HasSingleItem();
        string entry = string.Join('\n', log.Messages);
        await Assert.That(entry).Contains("/{organization}/_apis/git/repositories/{id}/items", StringComparison.Ordinal);
        await Assert.That(entry).Contains("500", StringComparison.Ordinal);
        await Assert.That(sentCredential).IsNotNull();
        await Assert.That(entry).DoesNotContain(sentCredential!, StringComparison.Ordinal);
        await Assert.That(entry).DoesNotContain(Commit, StringComparison.Ordinal);
        await Assert.That(entry).DoesNotContain(Folder, StringComparison.Ordinal);
    }

    /// <summary>
    /// Logs a failed branch list once, by its route template and status: no credential and no query reach the log.
    /// </summary>
    [Test]
    [Arguments("GitHub", "/repositories/{id}/branches", "per_page")]
    [Arguments("AzureDevOps", "/{organization}/_apis/git/repositories/{id}/refs", "filter")]
    public async Task BranchList_ThatFails_IsLoggedByItsRouteTemplateAlone(string provider, string template, string queryMember,
        CancellationToken cancellationToken)
    {
        // Arrange
        string? sentCredential = null;
        var log = new DesignerProviderTests.CapturedProviderLog();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            sentCredential = request.Headers.Authorization?.Parameter;
            return new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") };
        }), Credentials(), log);
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ListBranchesAsync(connection, repository, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(log.Messages).HasSingleItem();
        string entry = string.Join('\n', log.Messages);
        await Assert.That(entry).Contains(template, StringComparison.Ordinal);
        await Assert.That(entry).Contains("500", StringComparison.Ordinal);
        await Assert.That(sentCredential).IsNotNull();
        await Assert.That(entry).DoesNotContain(sentCredential!, StringComparison.Ordinal);
        await Assert.That(entry).DoesNotContain(queryMember, StringComparison.Ordinal);
    }

    /// <summary>
    /// Names the default branch of a GitHub repository in full, and none when GitHub states none that can be used.
    /// </summary>
    [Test]
    [Arguments("\"default_branch\":\"release/1.0\",", "refs/heads/release/1.0")]
    [Arguments("", null)]
    [Arguments("\"default_branch\":7,", null)]
    [Arguments("\"default_branch\":\"\",", null)]
    [Arguments("\"default_branch\":\"a\\nb\",", null)]
    [Arguments("\"default_branch\":\"../../../user\",", null)]
    [Arguments("\"default_branch\":\"release.lock\",", null)]
    public async Task GitHub_ResolvedRepository_NamesItsDefaultBranchInFull(string member, string? expected, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(request => request.RequestUri!.AbsolutePath == "/repositories/42"
            ? Json("{" + member + GitHubIdentity)
            : Json("[]"));

        // Act
        ResolvedHostedRepository repository = await services.Reader.ResolveByIdAsync(s_gitHub, "42", cancellationToken);

        // Assert
        await Assert.That(repository.DefaultBranch).IsEqualTo(expected);
    }

    /// <summary>
    /// Passes on the default branch of an Azure DevOps repository when it is a branch in full, and none otherwise.
    /// </summary>
    [Test]
    [Arguments("\"defaultBranch\":\"refs/heads/develop\",", "refs/heads/develop")]
    [Arguments("", null)]
    [Arguments("\"defaultBranch\":\"releases/current\",", null)]
    [Arguments("\"defaultBranch\":\"refs/heads/\",", null)]
    [Arguments("\"defaultBranch\":\"refs/heads/a/../b\",", null)]
    [Arguments("\"defaultBranch\":\"refs/heads/a b\",", null)]
    public async Task AzureDevOps_ResolvedRepository_NamesItsDefaultBranchInFull(string member, string? expected, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Approved(request => request.RequestUri!.AbsolutePath.EndsWith("/refs", StringComparison.Ordinal)
            ? Json("""{"value":[]}""")
            : Json("{" + member + AdoIdentity));

        // Act
        ResolvedHostedRepository repository = await services.Reader.ResolveByIdAsync(s_ado, AdoId, cancellationToken);

        // Assert
        await Assert.That(repository.DefaultBranch).IsEqualTo(expected);
    }

    /// <summary>
    /// Refuses a missing connection as a mistake of the caller in every other read that takes one, before anything is
    /// used.
    /// </summary>
    [Test]
    [Arguments("list")]
    [Arguments("page")]
    [Arguments("locator")]
    [Arguments("id")]
    [Arguments("origin")]
    [Arguments("commit")]
    [Arguments("head")]
    [Arguments("branches")]
    [Arguments("tree")]
    public async Task Read_WithoutAConnection_IsAnArgumentFailure(string read, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = RefusingEveryUse();
        HostedRepositoryReader reader = services.Reader;
        _ = GitObjectId.TryParse(Commit, out GitObjectId? commit);
        Func<Task> act = read switch
        {
            "list" => () => reader.ListAsync(null!, cancellationToken),
            "page" => () => reader.ListPageAsync(null!, null, cancellationToken),
            "locator" => () => reader.ResolveAsync(null!, "Owner/ledger", cancellationToken),
            "id" => () => reader.ResolveByIdAsync(null!, "42", cancellationToken),
            "origin" => () => reader.ResolveOriginAsync(null!, "https://github.com/Owner/ledger.git", cancellationToken),
            "commit" => () => reader.VerifyCommitAsync(null!, "42", commit!, cancellationToken),
            "head" => () => reader.ReadHeadAsync(null!, s_gitHubRepository, "refs/heads/main", cancellationToken),
            "branches" => () => reader.ListBranchesAsync(null!, s_gitHubRepository, cancellationToken),
            "tree" => () => reader.ReadTreeAsync(null!, s_gitHubRepository, Commit, new HostedTreeRequest("", false, 64), cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(read), read, "The read is not known.")
        };

        // Act
        ArgumentNullException? failure = await Assert.That(act).ThrowsExactly<ArgumentNullException>();

        // Assert
        await Assert.That(failure!.ParamName).IsEqualTo("connection");
    }
    private static HostedTestServices Approved(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new DesignerProviderTests.CallbackHandler(respond), Credentials());

    /// <summary>
    /// Fails the test on every request to a provider and on every read of the approved credential.
    /// </summary>
    private static HostedTestServices RefusingEveryUse() => new(new DesignerProviderTests.CallbackHandler(_ =>
        Task.FromException<HttpResponseMessage>(new InvalidOperationException("A refused request may not contact a provider."))),
        new ProviderCredentials(ApprovedScopes(), _ => throw new InvalidOperationException("A refused request may not read a credential.")));

    private static ProviderCredentials Credentials() => new(ApprovedScopes(), _ => Token);

    private static string ApprovedScopes() => $"{s_workspace:D}=https://github.com,{s_workspace:D}=https://dev.azure.com/approved";

    private static (WorkspaceProviderConnection Connection, ResolvedHostedRepository Repository) Target(string provider) =>
        provider == "GitHub" ? (s_gitHub, s_gitHubRepository) : (s_ado, s_adoRepository);

    private static string GitHubCommit(string commit, string tree) => $$$"""{"sha":"{{{commit}}}","tree":{"sha":"{{{tree}}}"}}""";

    private static string GitHubBranches(IEnumerable<(string Name, string Commit)> branches) =>
        "[" + string.Join(',', branches.Select(branch => $$$"""{"name":"{{{branch.Name}}}","commit":{"sha":"{{{branch.Commit}}}"}}""")) + "]";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string ObjectId(int number) => number.ToString("x40", CultureInfo.InvariantCulture);

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };
}
