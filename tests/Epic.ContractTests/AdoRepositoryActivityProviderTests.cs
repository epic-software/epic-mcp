using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;

namespace Epic.ContractTests;

/// <summary>
/// Exercises exact Azure Repos commit and pull request reads through the admitted transport.
/// </summary>
[Property("Requirement", "workspace-repositories-browser-main-activity")]
public sealed class AdoRepositoryActivityProviderTests
{
    private const string Tip = "1111111111111111111111111111111111111111";
    private const string Contained = "2222222222222222222222222222222222222222";
    private const string Ambiguous = "3333333333333333333333333333333333333333";
    private const string Missing = "4444444444444444444444444444444444444444";
    private const string AssociationUnavailable = "5555555555555555555555555555555555555555";
    private const string OtherBatch = "6666666666666666666666666666666666666666";
    private const string AzureRepository = "4402c44f-ef18-4c1b-80bd-d92498490342";
    private const string CommitRoute = "/northwind/_apis/git/repositories/" + AzureRepository + "/commits?api-version=7.1&searchCriteria.ids=";
    private const string PullRoute = "/northwind/team/_apis/git/repositories/" + AzureRepository + "/pullrequestquery?api-version=7.1";
    private static readonly Uri Endpoint = new("https://dev.azure.com/northwind/");
    private static readonly Uri Browser = new(Endpoint, "team/_git/repository");

    [Test]
    public async Task QueriesOnlyObservedCommitsAndPrefersAUniqueMergeTip()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        string[] commits = [Tip, AssociationUnavailable, Contained, Ambiguous, Missing];
        using HostedTestServices services = CreateServices(async request =>
        {
            if (request.Method == HttpMethod.Get && request.RequestUri!.PathAndQuery == BatchRoute(commits))
            {
                return Observed(Ambiguous, Tip, Contained, AssociationUnavailable);
            }

            await AssertPullQueryAsync(request, [Tip, AssociationUnavailable, Contained, Ambiguous], token);
            return Json(new
            {
                results = new[]
                {
                    new Dictionary<string, object> { [Tip] = new[] { Pull(17) } },
                    new Dictionary<string, object>
                    {
                        [Tip] = new[] { Pull(18) },
                        [AssociationUnavailable] = new[] { new { pullRequestId = 19 } },
                        [Contained] = new[]
                        {
                            Pull(17), Pull(18, "refs/heads/wrong"), Pull(19, status: "abandoned"),
                            Pull(20, repo: "e061086f-5773-4719-8ee6-19aa00202b7e")
                        },
                        [Ambiguous] = new[] { Pull(17), Pull(18) }
                    }
                }
            });
        });

        RepositoryActivityLinksRead result = await ReadLinksAsync(services, commits, token);

        await Assert.That(result.Incomplete).IsTrue();
        await Assert.That(result.Links[Tip].PullRequestUrl).IsEqualTo(new Uri(Browser.AbsoluteUri + "/pullrequest/17"));
        await Assert.That(result.Links[Contained].PullRequestNumber).IsEqualTo(17);
        await Assert.That(result.Links[Ambiguous].PullRequestUrl).IsNull();
        await Assert.That(result.Links[AssociationUnavailable].PullRequestUrl).IsNull();
        await Assert.That(result.Links.ContainsKey(Missing)).IsFalse();
    }

    [Test]
    public async Task IgnoresUnexpectedCommitIdsWithoutHidingAnExactMatch()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        const string observed = "abcdefabcdefabcdefabcdefabcdefabcdefabcd";
        string[] commits = [observed, Missing];
        using HostedTestServices services = CreateServices(async request =>
        {
            if (request.Method == HttpMethod.Get && request.RequestUri!.PathAndQuery == BatchRoute(commits))
            {
                return Observed(OtherBatch, observed[..12], observed.ToUpperInvariant());
            }

            await AssertPullQueryAsync(request, [observed], token);
            return Json(new { results = new[] { new { }, new { } } });
        });

        RepositoryActivityLinksRead result = await ReadLinksAsync(services, commits, token);

        await Assert.That(result.Incomplete).IsTrue();
        await Assert.That(result.Links.Keys).IsEquivalentTo([observed]);
        await Assert.That(result.Links[observed].CommitUrl).IsEqualTo(new Uri(Browser.AbsoluteUri + "/commit/" + observed));
    }

    [Test]
    public async Task ResolvesObservedBatchWhileAnotherBatchIsStalled()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        string[] firstBatch = [Tip, AssociationUnavailable, Contained, Ambiguous, Missing];
        var slowBatchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowSlowBatchToFail = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstPullQueryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using HostedTestServices services = CreateServices(async request =>
        {
            switch (request.RequestUri!.PathAndQuery)
            {
                case CommitRoute + OtherBatch when request.Method == HttpMethod.Get:
                    slowBatchStarted.SetResult();
                    await allowSlowBatchToFail.Task.WaitAsync(token);
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                case var route when route == BatchRoute(firstBatch) && request.Method == HttpMethod.Get:
                    return Observed(Tip);
                default:
                    await AssertPullQueryAsync(request, [Tip], token);
                    firstPullQueryStarted.SetResult();
                    return Json(new { results = new object[] { new Dictionary<string, object> { [Tip] = new[] { Pull(17) } }, new { } } });
            }
        });

        Task<RepositoryActivityLinksRead> read = ReadLinksAsync(services, [.. firstBatch, OtherBatch], token);
        try
        {
            await Task.WhenAll(slowBatchStarted.Task, firstPullQueryStarted.Task).WaitAsync(TimeSpan.FromSeconds(5), token);
        }
        finally
        {
            allowSlowBatchToFail.SetResult();
        }

        RepositoryActivityLinksRead result = await read;
        await Assert.That(result.Incomplete).IsTrue();
        await Assert.That(result.Links.Count).IsEqualTo(1);
        await Assert.That(result.Links[Tip].PullRequestNumber).IsEqualTo(17);
    }

    [Test]
    [Arguments("missing")]
    [Arguments("null")]
    [Arguments("\"17\"")]
    [Arguments("0")]
    [Arguments("2147483648")]
    public async Task MalformedEligiblePullIdSuppressesOnlyItsAssociationAndBlocksFallback(string malformedId)
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        string[] commits = [Tip, Contained, Ambiguous];
        object malformed = malformedId == "missing"
            ? new { status = "completed", targetRefName = "refs/heads/main", repository = new { id = AzureRepository } }
            : Pull(JsonSerializer.Deserialize<JsonElement>(malformedId));
        using HostedTestServices services = CreateServices(async request =>
        {
            if (request.Method == HttpMethod.Get && request.RequestUri!.PathAndQuery == BatchRoute(commits))
            {
                return Observed(commits);
            }

            await AssertPullQueryAsync(request, commits, token);
            return Json(new
            {
                results = new[]
                {
                    new Dictionary<string, object> { [Tip] = new[] { malformed } },
                    new Dictionary<string, object>
                    {
                        [Tip] = new[] { Pull(17) },
                        [Contained] = new[] { Pull(18), malformed },
                        [Ambiguous] = new[] { Pull(19), Pull(null, "refs/heads/unrelated") }
                    }
                }
            });
        });

        RepositoryActivityLinksRead result = await ReadLinksAsync(services, commits, token);

        await Assert.That(result.Incomplete).IsTrue();
        await Assert.That(result.Links[Tip].CommitUrl).IsEqualTo(new Uri(Browser.AbsoluteUri + "/commit/" + Tip));
        await Assert.That(result.Links[Tip].PullRequestUrl).IsNull();
        await Assert.That(result.Links[Contained].CommitUrl).IsEqualTo(new Uri(Browser.AbsoluteUri + "/commit/" + Contained));
        await Assert.That(result.Links[Contained].PullRequestUrl).IsNull();
        await Assert.That(result.Links[Ambiguous].PullRequestNumber).IsEqualTo(19);
    }

    private static HostedTestServices CreateServices(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) =>
        new(new DesignerProviderTests.CallbackHandler(respond), new FixedProviderCredentials(() => "synthetic-token"));

    private static string BatchRoute(string[] commits) => CommitRoute + string.Join("%2C", commits);

    private static HttpResponseMessage Observed(params string[] commits) =>
        Json(new { value = commits.Select(commit => new { commitId = commit }).ToArray() });

    private static async Task AssertPullQueryAsync(HttpRequestMessage request, string[] commits, CancellationToken token)
    {
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.RequestUri!.PathAndQuery).IsEqualTo(PullRoute);
        JsonElement body = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
        JsonElement[] queries = [.. body.GetProperty("queries").EnumerateArray()];
        await Assert.That(queries.Select(query => query.GetProperty("type").GetString()!))
            .IsEquivalentTo(["lastMergeCommit", "commit"], CollectionOrdering.Matching);
        foreach (JsonElement query in queries)
        {
            await Assert.That(query.GetProperty("items").EnumerateArray().Select(item => item.GetString()!))
                .IsEquivalentTo(commits, CollectionOrdering.Matching);
        }
    }

    private static Task<RepositoryActivityLinksRead> ReadLinksAsync(HostedTestServices services, string[] commits,
        CancellationToken token)
    {
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "AzureDevOps", Endpoint);
        var identity = new ProviderRepositoryDto("ado", Endpoint.AbsoluteUri.TrimEnd('/'), AzureRepository);
        var repository = new HostedRemoteIdentity(identity, "team/repository", Browser) { BrowserAddress = new(Endpoint, Browser, null) };
        GitObjectId[] ids = commits.Select(hash => GitObjectId.TryParse(hash, out GitObjectId? commit)
            ? commit : throw new InvalidOperationException("The test commit ID is invalid.")).ToArray();
        return new RepositoryActivityLinks(services.Reader, TimeProvider.System).ResolveAsync(connection, repository, "main", ids, token);
    }

    private static object Pull(object? id, string branch = "refs/heads/main", string status = "completed", string repo = AzureRepository) => new
    {
        pullRequestId = id,
        status,
        targetRefName = branch,
        repository = new { id = repo }
    };

    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
}
