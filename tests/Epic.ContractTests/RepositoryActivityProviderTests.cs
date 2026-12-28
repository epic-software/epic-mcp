using System.Net;
using System.Net.Http.Json;
using Epic.Connectors.GitHub.Transport;
using Epic.Providers.Http;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;

namespace Epic.ContractTests;

/// <summary>
/// Exercises exact GitHub activity associations through the shared provider transport.
/// </summary>
[Property("Requirement", "workspace-repositories-browser-main-activity")]
public sealed class RepositoryActivityProviderTests
{
    private const string Tip = "1111111111111111111111111111111111111111";
    private const string Contained = "2222222222222222222222222222222222222222";
    private const string Ambiguous = "3333333333333333333333333333333333333333";
    private const string Missing = "4444444444444444444444444444444444444444";
    private const string AssociationUnavailable = "5555555555555555555555555555555555555555";

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task GitHub_RequiresAHostedCommitAndOneMergedPullInTheVerifiedTarget(bool associationFails, bool malformedNumber)
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        var endpoint = new Uri("https://github.com/");
        var browser = new Uri(endpoint, "team/repository");
        var identity = new ProviderRepositoryDto("github", "https://github.com/team", "42");
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request => request.RequestUri!.PathAndQuery switch
        {
            "/repositories/42/git/commits/" + Missing => new HttpResponseMessage(HttpStatusCode.NotFound),
            "/repositories/42/commits?sha=" + Tip + "&per_page=50" =>
                Json(new[] { new { sha = Tip }, new { sha = Ambiguous }, new { sha = AssociationUnavailable } }),
            "/repos/team/repository/commits/" + Missing + "/pulls?per_page=10" => new HttpResponseMessage(HttpStatusCode.UnprocessableEntity),
            "/repos/team/repository/commits/" + Tip + "/pulls?per_page=10" => Json(new[] { GitHubPull(7), GitHubPull(8, "wrong"), GitHubPull(9, repo: 99), GitHubPull(10, merged: false) }),
            "/repos/team/repository/commits/" + Contained + "/pulls?per_page=10" => Json(new[] { GitHubPull(7) }),
            "/repos/team/repository/commits/" + Ambiguous + "/pulls?per_page=10" => Json(new[] { GitHubPull(7), GitHubPull(8) }),
            "/repos/team/repository/commits/" + AssociationUnavailable + "/pulls?per_page=10" => associationFails
                ? new HttpResponseMessage(HttpStatusCode.Forbidden)
                : Json(malformedNumber ? new[] { GitHubPull(7), GitHubPull("malformed") } : Array.Empty<object>()),
            _ => throw new InvalidOperationException("The read did not use an expected GitHub route.")
        }), new FixedProviderCredentials(() => "synthetic-token"));

        RepositoryActivityLinksRead result = await ReadLinksAsync(services, "GitHub", endpoint, browser, identity, token);
        IReadOnlyDictionary<string, RepositoryActivityLink> links = result.Links;

        await Assert.That(result.Incomplete).IsEqualTo(associationFails || malformedNumber);

        await Assert.That(links[Tip].PullRequestUrl).IsEqualTo(new Uri(browser.AbsoluteUri + "/pull/7"));
        await Assert.That(links[Contained].PullRequestNumber).IsEqualTo(7);
        await Assert.That(links[Ambiguous].PullRequestUrl).IsNull();
        await Assert.That(links[AssociationUnavailable].CommitUrl).IsEqualTo(new Uri(browser.AbsoluteUri + "/commit/" + AssociationUnavailable));
        await Assert.That(links[AssociationUnavailable].PullRequestUrl).IsNull();
        await Assert.That(links.ContainsKey(Missing)).IsFalse();
    }

    [Test]
    public async Task GitHub_FullAssociationPageCannotProveOneMerge()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        var endpoint = new Uri("https://github.com/");
        var browser = new Uri(endpoint, "team/repository");
        var identity = new ProviderRepositoryDto("github", "https://github.com/team", "42");
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request => request.RequestUri!.PathAndQuery switch
        {
            "/repos/team/repository/commits/" + Tip + "/pulls?per_page=10" =>
                Json(Enumerable.Range(1, 10).Select(number => GitHubPull(number, number == 1 ? "main" : "other")).ToArray()),
            "/repositories/42/git/commits/" + Tip => Json(new { sha = Tip }),
            _ => throw new InvalidOperationException("Unexpected GitHub route.")
        }), new FixedProviderCredentials(() => "synthetic-token"));
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", endpoint);
        var repository = new HostedRemoteIdentity(identity, "team/repository", browser) { BrowserAddress = new(endpoint, browser, null) };
        var reader = new RepositoryActivityLinks(services.Reader, TimeProvider.System);

        RepositoryActivityLinksRead result = await reader.ResolveAsync(connection, repository, "main", [ReadId(Tip)], token);

        await Assert.That(result.Incomplete).IsTrue();
        await Assert.That(result.Links[Tip].PullRequestNumber).IsNull();
        await Assert.That(result.Links[Tip].PullRequestUrl).IsNull();
    }

    [Test]
    public async Task GitHub_ConcurrentOpenAndRefreshReuseTheSameAnonymousHistory()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        string[] hashes = Enumerable.Range(1, 25).Select(number => number.ToString("x40", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        GitObjectId[] commits = hashes.Select(ReadId).ToArray();
        int reads = 0;
        int identityReads = 0;
        var endpoint = new Uri("https://github.com/");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(async request =>
        {
            string route = request.RequestUri!.PathAndQuery;
            if (route == "/repos/team/repository")
            {
                Interlocked.Increment(ref identityReads);
                return Json(new { id = 42, name = "repository", owner = new { login = "team" } });
            }

            Interlocked.Increment(ref reads);
            if (route == $"/repositories/42/commits?sha={hashes[0]}&per_page=50")
            {
                entered.SetResult();
                await release.Task.WaitAsync(token);
                return Json(hashes.Select(sha => new { sha }).ToArray());
            }
            if (hashes.Any(hash => route == $"/repos/team/repository/commits/{hash}/pulls?per_page=10"))
            {
                return Json(Array.Empty<object>());
            }
            throw new InvalidOperationException("The batched read should not issue a redundant exact commit GET.");
        }), new FixedProviderCredentials(() => null));
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", endpoint);
        var links = new RepositoryActivityLinks(services.Reader, TimeProvider.System);

        Task<RepositoryActivityLinksRead> first = OpenAsync();
        Task<RepositoryActivityLinksRead> second;
        try
        {
            await entered.Task.WaitAsync(token);
            second = OpenAsync();
            await Assert.That(second.IsCompleted).IsFalse();
        }
        finally
        {
            release.TrySetResult();
        }

        RepositoryActivityLinksRead[] results = await Task.WhenAll(first, second, OpenAsync());
        await Assert.That(reads).IsEqualTo(26);
        await Assert.That(identityReads).IsEqualTo(3);
        foreach (RepositoryActivityLinksRead result in results)
        {
            await Assert.That(result.Links.Count).IsEqualTo(25);
            await Assert.That(result.Incomplete).IsFalse();
        }

        async Task<RepositoryActivityLinksRead> OpenAsync()
        {
            HostedRemoteIdentity? repository = await links.ResolveOriginAsync(connection, "https://github.com/team/repository", token);
            return await links.ResolveAsync(connection, repository!, "main", commits, token);
        }
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task GitHub_AnonymousRefreshRetriesAMalformedAssociation(bool hiddenCommit, bool negativeNumber)
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        int associationReads = 0;
        int commitReads = 0;
        var endpoint = new Uri("https://github.com/");
        var browser = new Uri(endpoint, "team/repository");
        var identity = new ProviderRepositoryDto("github", "https://github.com/team", "42");
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request => request.RequestUri!.PathAndQuery switch
        {
            "/repos/team/repository/commits/" + Tip + "/pulls?per_page=10" => ++associationReads == 1
                ? Json(new[] { GitHubPull(7), GitHubPull(negativeNumber ? -7 : "malformed") })
                : Json(new[] { GitHubPull(7) }),
            "/repositories/42/git/commits/" + Tip => RecordCommitRead(),
            _ => throw new InvalidOperationException("The read did not use an expected GitHub route.")
        }), new FixedProviderCredentials(() => null));
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", endpoint);
        var repository = new HostedRemoteIdentity(identity, "team/repository", browser) { BrowserAddress = new(endpoint, browser, null) };
        GitObjectId[] commits = [ReadId(Tip)];
        var reader = new RepositoryActivityLinks(services.Reader, TimeProvider.System);

        RepositoryActivityLinksRead first = await reader.ResolveAsync(connection, repository, "main", commits, token);
        await Assert.That(first.Incomplete).IsTrue();
        await Assert.That(first.Links.GetValueOrDefault(Tip)?.PullRequestUrl).IsNull();
        await Assert.That(first.Links.ContainsKey(Tip)).IsEqualTo(!hiddenCommit);

        RepositoryActivityLinksRead second = await reader.ResolveAsync(connection, repository, "main", commits, token);
        await Assert.That(second.Incomplete).IsFalse();
        await Assert.That(second.Links[Tip].PullRequestNumber).IsEqualTo(7);
        await Assert.That(associationReads).IsEqualTo(2);
        await Assert.That(commitReads).IsEqualTo(1);

        HttpResponseMessage RecordCommitRead()
        {
            commitReads++;
            return hiddenCommit ? new HttpResponseMessage(HttpStatusCode.NotFound) : Json(new { sha = Tip });
        }
    }

    [Test]
    public async Task GitHub_AnonymousObservationsExpireAndNeverReplaceAnAuthenticatedOrDifferentWorkspaceRead()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        int requests = 0;
        string? configuredCredential = null;
        var clock = new ActivityClock();
        var endpoint = new Uri("https://github.com/");
        var browser = new Uri(endpoint, "team/repository");
        var identity = new ProviderRepositoryDto("github", "https://github.com/team", "42");
        using var handler = new DesignerProviderTests.CallbackHandler(request =>
        {
            requests++;
            int number = request.Headers.Authorization is null ? 7 : 8;
            return Json(new[] { GitHubPull(number) });
        });
        using var transport = new GitHubTransport(handler, clock);
        var http = new HostedProviderHttp(transport, new FixedProviderCredentials(() => configuredCredential), clock, null);
        var provider = new HostedRepositoryReader(() => http, () => throw new InvalidOperationException("Unexpected Azure provider."));
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", endpoint);
        var repository = new HostedRemoteIdentity(identity, "team/repository", browser) { BrowserAddress = new(endpoint, browser, null) };
        GitObjectId[] commits = [ReadId(Tip)];
        var links = new RepositoryActivityLinks(provider, clock);

        await Assert.That(await ReadAsync(connection)).IsEqualTo(7);
        await Assert.That(await ReadAsync(connection)).IsEqualTo(7);
        await Assert.That(requests).IsEqualTo(1);

        configuredCredential = "synthetic-token";
        await Assert.That(await ReadAsync(connection)).IsEqualTo(8);
        configuredCredential = null;
        await Assert.That(await ReadAsync(connection with { WorkspaceId = Guid.NewGuid() })).IsEqualTo(7);
        await Assert.That(requests).IsEqualTo(3);

        clock.Advance(TimeSpan.FromMinutes(5));
        await Assert.That(await ReadAsync(connection)).IsEqualTo(7);
        await Assert.That(requests).IsEqualTo(4);

        async Task<int?> ReadAsync(WorkspaceProviderConnection target) =>
            (await links.ResolveAsync(target, repository, "main", commits, token)).Links[Tip].PullRequestNumber;
    }

    [Test]
    public async Task GitHub_AnonymousAllowanceIncludesLiveOriginsAndRotationCannotBypassIt()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        int requests = 0;
        int credentialReads = 0;
        bool rotate = false;
        var clock = new ActivityClock();
        var endpoint = new Uri("https://github.com/");
        var browser = new Uri(endpoint, "team/repository");
        var identity = new ProviderRepositoryDto("github", "https://github.com/team", "42");
        using var pipeline = new ProviderPipeline(ProviderEndpoint.GitHub, new DesignerProviderTests.CallbackHandler(request =>
        {
            requests++;
            return request.RequestUri!.AbsolutePath == "/repos/team/repository"
                ? Json(new { id = 42, name = "repository", owner = new { login = "team" } })
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }), clock);
        using var transport = new GitHubTransport(pipeline, clock);
        var credentials = new FixedProviderCredentials(() => rotate && Interlocked.Increment(ref credentialReads) == 1
            ? "synthetic-token" : null);
        var http = new HostedProviderHttp(transport, credentials, clock, null);
        var provider = new HostedRepositoryReader(() => http, () => throw new InvalidOperationException("Unexpected Azure provider."));
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", endpoint);
        var repository = new HostedRemoteIdentity(identity, "team/repository", browser) { BrowserAddress = new(endpoint, browser, null) };
        GitObjectId[] commits = [ReadId(Tip)];
        var links = new RepositoryActivityLinks(provider, clock);

        for (int view = 0; view < 12; view++)
        {
            WorkspaceProviderConnection scope = connection with { WorkspaceId = Guid.NewGuid() };
            HostedRemoteIdentity? observed = await links.ResolveOriginAsync(scope, browser.AbsoluteUri, token);
            RepositoryActivityLinksRead result = await links.ResolveAsync(scope, observed!, "main", commits, token);
            await Assert.That(result.Incomplete).IsTrue();
        }

        await Assert.That(() => links.ResolveOriginAsync(connection, browser.AbsoluteUri, token))
            .ThrowsExactly<WorkspaceProviderException>();
        await Assert.That(requests).IsEqualTo(36);

        // A selected authenticated view must account for the actual anonymous dispatch after token removal.
        rotate = true;
        await Assert.That((await links.ResolveAsync(connection, repository, "main", commits, token)).Incomplete).IsTrue();
        await Assert.That(requests).IsEqualTo(36);
        rotate = false;

        await Assert.That(await provider.ResolveOriginAsync(connection, browser.AbsoluteUri, token)).IsNotNull();
        await Assert.That(requests).IsEqualTo(37);
        clock.Advance(TimeSpan.FromHours(1));
        HostedRemoteIdentity? current = await links.ResolveOriginAsync(connection, browser.AbsoluteUri, token);
        await links.ResolveAsync(connection, current!, "main", commits, token);
        await Assert.That(requests).IsEqualTo(40);
    }

    [Test]
    [Arguments(true, 10)]
    [Arguments(false, 5)]
    public async Task GitHub_AnonymousActivityPausesOnSharedQuotaUntilReset(bool reportsReset, int waitMinutes)
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        var clock = new ActivityClock();
        int requests = 0;
        var endpoint = new Uri("https://github.com/");
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", endpoint);
        const string Origin = "https://github.com/team/repository";
        using var handler = new DesignerProviderTests.CallbackHandler(request =>
        {
            requests++;
            HttpResponseMessage response = request.RequestUri!.AbsolutePath == "/repos/team/repository"
                ? Json(new { id = 42, name = "repository", owner = new { login = "team" } })
                : Json(new[] { GitHubPull(7) });
            response.Headers.Add("X-RateLimit-Remaining", requests == 1 ? "24" : "59");
            if (reportsReset)
            {
                long reset = clock.GetUtcNow().AddMinutes(10).ToUnixTimeSeconds();
                response.Headers.Add("X-RateLimit-Reset", reset.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            return response;
        });
        using var transport = new GitHubTransport(handler, clock);
        var http = new HostedProviderHttp(transport, new FixedProviderCredentials(() => null), clock, null);
        var provider = new HostedRepositoryReader(() => http, () => throw new InvalidOperationException("Unexpected Azure provider."));
        var links = new RepositoryActivityLinks(provider, clock);
        HostedRemoteIdentity? repository = await links.ResolveOriginAsync(connection, Origin, token);

        RepositoryActivityLinksRead paused = await links.ResolveAsync(connection, repository!, "main", [ReadId(Tip)], token);
        await Assert.That(paused.Incomplete).IsTrue();
        await Assert.That(paused.Links).IsEmpty();
        clock.Advance(TimeSpan.FromMinutes(waitMinutes - 1));
        await Assert.That(() => links.ResolveOriginAsync(connection with { WorkspaceId = Guid.NewGuid() }, Origin, token))
            .ThrowsExactly<WorkspaceProviderException>();
        await Assert.That(requests).IsEqualTo(1);

        clock.Advance(TimeSpan.FromMinutes(1));
        RepositoryActivityLinksRead resumed = await links.ResolveAsync(connection, repository!, "main", [ReadId(Tip)], token);
        await Assert.That(resumed.Links[Tip].PullRequestNumber).IsEqualTo(7);
        await Assert.That(requests).IsEqualTo(2);
    }

    [Test]
    public async Task GitHub_AnonymousCacheSaturationLeavesOtherViewsIncomplete()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        int requests = 0;
        var allStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var endpoint = new Uri("https://github.com/");
        var browser = new Uri(endpoint, "team/repository");
        var identity = new ProviderRepositoryDto("github", "https://github.com/team", "42");
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(async _ =>
        {
            if (Interlocked.Increment(ref requests) == 16)
            {
                allStarted.SetResult();
            }

            await release.Task.WaitAsync(token);
            return Json(new[] { GitHubPull(7) });
        }), new FixedProviderCredentials(() => null));
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", endpoint);
        var repository = new HostedRemoteIdentity(identity, "team/repository", browser) { BrowserAddress = new(endpoint, browser, null) };
        GitObjectId[] commits = [ReadId(Tip)];
        var reader = new RepositoryActivityLinks(services.Reader, TimeProvider.System);

        Task<RepositoryActivityLinksRead>[] inFlight = Enumerable.Range(0, 16).Select(_ => OpenAsync()).ToArray();
        try
        {
            await allStarted.Task.WaitAsync(token);
            RepositoryActivityLinksRead extra = await OpenAsync();
            await Assert.That(extra.Incomplete).IsTrue();
            await Assert.That(extra.Links).IsEmpty();
            await Assert.That(requests).IsEqualTo(16);
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(inFlight);
        }

        Task<RepositoryActivityLinksRead> OpenAsync() => reader.ResolveAsync(connection with { WorkspaceId = Guid.NewGuid() },
            repository, "main", commits, token);
    }

    [Test]
    public async Task GitHub_RechecksAnAnonymousUnpublishedCommitAfterItsObservationExpires()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        var clock = new ActivityClock();
        int requests = 0;
        bool published = false;
        var endpoint = new Uri("https://github.com/");
        var browser = new Uri(endpoint, "team/repository");
        var identity = new ProviderRepositoryDto("github", "https://github.com/team", "42");
        using var handler = new DesignerProviderTests.CallbackHandler(_ =>
        {
            requests++;
            return published ? Json(new[] { GitHubPull(7) }) : new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var transport = new GitHubTransport(handler, clock);
        var http = new HostedProviderHttp(transport, new FixedProviderCredentials(() => null), clock, null);
        var provider = new HostedRepositoryReader(() => http, () => throw new InvalidOperationException("Unexpected Azure provider."));
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", endpoint);
        var repository = new HostedRemoteIdentity(identity, "team/repository", browser) { BrowserAddress = new(endpoint, browser, null) };
        GitObjectId[] commits = [ReadId(Tip)];
        var reader = new RepositoryActivityLinks(provider, clock);

        RepositoryActivityLinksRead absent = await OpenAsync();
        await Assert.That(absent.Incomplete).IsFalse();
        await Assert.That(absent.Links).IsEmpty();

        published = true;
        await Assert.That((await OpenAsync()).Links).IsEmpty();
        await Assert.That(requests).IsEqualTo(2);

        clock.Advance(TimeSpan.FromMinutes(5));
        await Assert.That((await OpenAsync()).Links[Tip].PullRequestNumber).IsEqualTo(7);
        await Assert.That(requests).IsEqualTo(3);

        Task<RepositoryActivityLinksRead> OpenAsync() => reader.ResolveAsync(connection, repository, "main", commits, token);
    }

    private sealed class ActivityClock : TimeProvider
    {
        private long _time;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _time;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(_time);
        internal void Advance(TimeSpan by) => _time += by.Ticks;
    }

    private static Task<RepositoryActivityLinksRead> ReadLinksAsync(HostedTestServices services, string provider, Uri endpoint,
        Uri browser, ProviderRepositoryDto identity, CancellationToken token)
    {
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), provider, endpoint);
        var repository = new HostedRemoteIdentity(identity, "team/repository", browser) { BrowserAddress = new(endpoint, browser, null) };
        GitObjectId[] ids = new[] { Tip, AssociationUnavailable, Contained, Ambiguous, Missing }.Select(ReadId).ToArray();
        return new RepositoryActivityLinks(services.Reader, TimeProvider.System).ResolveAsync(connection, repository, "main", ids, token);
    }

    private static GitObjectId ReadId(string value) => GitObjectId.TryParse(value, out GitObjectId? commit)
        ? commit : throw new InvalidOperationException("The test commit ID is invalid.");

    private static object GitHubPull(object number, string branch = "main", int repo = 42, bool merged = true) => new
    {
        number,
        merged_at = merged ? "2026-01-01T10:00:00Z" : null,
        @base = new { @ref = branch, repo = new { id = repo } }
    };

    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
}
