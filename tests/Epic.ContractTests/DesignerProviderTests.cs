using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Text;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Epic.Workspace.Data.Providers;
using Xunit;

namespace Epic.ContractTests;

/// <summary>
/// Exercises the actual provider transport and its credential boundary without live credentials.
/// </summary>
public sealed class DesignerProviderTests
{
    private const string Head = "1111111111111111111111111111111111111111";
    private const string RootTree = "2222222222222222222222222222222222222222";
    private const string ChildTree = "3333333333333333333333333333333333333333";
    private const string Blob = "4444444444444444444444444444444444444444";
    private const string LastChange = "5555555555555555555555555555555555555555";
    private const string RefName = "refs/heads/main";
    private const string Path = "src/Quote.cs";
    private const string File = "  first\r\n  second\r\nthird";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// Accepts an empty blob only when the provider confirms a full response.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.PartialContent)]
    [EpicRequirement("designer-complete-hosted-reads")]
    public async Task BlobRead_RequiresCompleteResponse(HttpStatusCode status)
    {
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        var route = new Uri("https://api.github.com/repositories/42/git/blobs/example");
        using var http = new HostedProviderHttp(new HttpClient(new CallbackHandler(_ => new HttpResponseMessage(status)
        {
            Content = new ByteArrayContent(status == HttpStatusCode.PartialContent ? [(byte)65] : [])
        })), new ProviderCredentialScopes(null, _ => null));

        if (status == HttpStatusCode.OK)
        {
            Assert.Empty(await http.BlobAsync(connection, route, "application/vnd.github.raw+json", 32, Cancellation));
        }
        else
        {
            WorkspaceProviderException failure = await Assert.ThrowsAsync<WorkspaceProviderException>(() =>
                http.BlobAsync(connection, route, "application/vnd.github.raw+json", 32, Cancellation));
            Assert.Equal(WorkspaceProviderFailure.Unavailable, failure.Failure);
        }
    }

    /// <summary>
    /// Distinguishes a secondary throttle from an anonymous refusal even without retry headers.
    /// </summary>
    [Theory]
    [InlineData("""{"message":"You have exceeded a secondary rate limit."}""", false, WorkspaceProviderFailure.Unavailable)]
    [InlineData("""{"message":"Resource not accessible."}""", false, WorkspaceProviderFailure.NotFound)]
    [InlineData("{", false, WorkspaceProviderFailure.NotFound)]
    [InlineData("""{"message":"You have exceeded a secondary rate limit."}""", true, WorkspaceProviderFailure.NotFound)]
    [EpicRequirement("designer-github-secondary-throttling")]
    public async Task AnonymousGitHubForbidden_RecognizesOnlyABoundedThrottleMessage(string body, bool oversized,
        WorkspaceProviderFailure expected)
    {
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        using var reader = new HostedRepositoryReader(new HttpClient(new CallbackHandler(request =>
        {
            Assert.Null(request.Headers.Authorization);
            var response = new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent(oversized ? body.PadRight(32 * 1024) : body, Encoding.UTF8, "application/json")
            };
            response.Headers.Add("X-RateLimit-Remaining", "11");
            return response;
        })), new ProviderCredentialScopes(null, _ => null));

        WorkspaceProviderException failure = await Assert.ThrowsAsync<WorkspaceProviderException>(() =>
            reader.ResolveAsync(connection, "owner/repository", Cancellation));
        Assert.Equal(expected, failure.Failure);
    }

    /// <summary>
    /// Requires an exact Azure Repos match or a complete search before deciding whether a ref exists.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.OK, true, null, null)]
    [InlineData(HttpStatusCode.OK, false, null, WorkspaceProviderFailure.NotFound)]
    [InlineData(HttpStatusCode.NotFound, false, null, WorkspaceProviderFailure.Unavailable)]
    [InlineData(HttpStatusCode.PartialContent, true, null, WorkspaceProviderFailure.Unavailable)]
    [InlineData(HttpStatusCode.OK, false, "next+page&check", WorkspaceProviderFailure.Unavailable)]
    [EpicRequirement("designer-complete-hosted-reads")]
    public async Task AzureReposHead_FollowsContinuationUntilExactMatchOrExhaustion(HttpStatusCode finalStatus, bool exact,
        string? finalToken, WorkspaceProviderFailure? expectedFailure)
    {
        const string continuation = "next+page&check";
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = AzureRepo();
        var queries = new List<string>();
        using var reader = new HostedRepositoryReader(new HttpClient(new CallbackHandler(request =>
        {
            queries.Add(request.RequestUri!.Query);
            Assert.InRange(queries.Count, 1, 2);
            return queries.Count == 1
                ? RefPage(HttpStatusCode.OK, false, continuation)
                : RefPage(finalStatus, exact, finalToken);
        })), new ProviderCredentialScopes(null, _ => null));

        if (expectedFailure is { } expected)
        {
            WorkspaceProviderException failure = await Assert.ThrowsAsync<WorkspaceProviderException>(() =>
                reader.ReadHeadAsync(connection, repository, "refs/heads/main", Cancellation));
            Assert.Equal(expected, failure.Failure);
        }
        else
        {
            Assert.Equal("0123456789abcdef0123456789abcdef01234567",
                await reader.ReadHeadAsync(connection, repository, "refs/heads/main", Cancellation));
        }

        Assert.Equal(2, queries.Count);
        Assert.All(queries, query => Assert.Contains("filter=heads%2Fmain", query, StringComparison.Ordinal));
        Assert.DoesNotContain("continuationToken=", queries[0], StringComparison.Ordinal);
        Assert.Contains("continuationToken=next%2Bpage%26check", queries[1], StringComparison.Ordinal);
    }

    /// <summary>
    /// Distinguishes a truncated search from a complete result on the last allowed page.
    /// </summary>
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, WorkspaceProviderFailure.NotFound)]
    [InlineData(false, WorkspaceProviderFailure.Unavailable)]
    [EpicRequirement("designer-complete-hosted-reads")]
    public async Task AzureReposHead_BoundsDistinctContinuationTokens(bool exact, WorkspaceProviderFailure? failure)
    {
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = AzureRepo();
        int reads = 0;
        using var reader = new HostedRepositoryReader(new HttpClient(new CallbackHandler(_ =>
        {
            int page = ++reads;
            Assert.InRange(page, 1, 8);
            return RefPage(HttpStatusCode.OK, page == 8 && exact,
                page < 8 || failure == WorkspaceProviderFailure.Unavailable ? $"page-{page}" : null);
        })), new ProviderCredentialScopes(null, _ => null));

        if (failure is { } expected)
        {
            WorkspaceProviderException error = await Assert.ThrowsAsync<WorkspaceProviderException>(() =>
                reader.ReadHeadAsync(connection, repository, "refs/heads/main", Cancellation));
            Assert.Equal(expected, error.Failure);
        }
        else
        {
            Assert.Equal("0123456789abcdef0123456789abcdef01234567",
                await reader.ReadHeadAsync(connection, repository, "refs/heads/main", Cancellation));
        }

        Assert.Equal(8, reads);
    }

    /// <summary>
    /// Preserves the caller's cancellation during a continuation request.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-complete-hosted-reads")]
    public async Task AzureReposHead_CancellationDuringContinuationPropagates()
    {
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = AzureRepo();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        int requests = 0;
        using var reader = new HostedRepositoryReader(new HttpClient(new CallbackHandler(_ =>
        {
            if (++requests == 2)
            {
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            }

            return RefPage(HttpStatusCode.OK, false, "next");
        })), new ProviderCredentialScopes(null, _ => null));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            reader.ReadHeadAsync(connection, repository, "refs/heads/main", stop.Token));
        Assert.Equal(2, requests);
    }

    private static (WorkspaceProviderConnection Connection, ResolvedHostedRepository Repository) AzureRepo()
    {
        const string endpoint = "https://dev.azure.com/approved";
        const string repositoryId = "10000000-0000-0000-0000-000000000001";
        return (new(Guid.NewGuid(), Guid.NewGuid(), "AzureDevOps", new(endpoint)),
            new(new("ado", endpoint, repositoryId), "Project/Repo", "Repo", new(endpoint + "/Project/_git/Repo")));
    }

    private static HttpResponseMessage RefPage(HttpStatusCode status, bool exact, string? continuation)
    {
        string body = exact
            ? """{"value":[{"name":"refs/heads/main","objectId":"0123456789abcdef0123456789abcdef01234567"}]}"""
            : """{"value":[{"name":"refs/heads/main-old"}]}""";
        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (continuation is not null)
        {
            response.Headers.Add("x-ms-continuationtoken", continuation);
        }

        return response;
    }

    /// <summary>
    /// Attaches the operator credential only when both the workspace and endpoint are approved.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-scoped-credentials")]
    public async Task AzureDevOpsCredential_RequiresTheApprovedWorkspaceAndEndpoint()
    {
        var workspace = Guid.NewGuid();
        var scopes = new ProviderCredentialScopes($"{workspace:D}=https://dev.azure.com/approved", name =>
            name == "EPIC_ADO_PAT" ? "synthetic-token" : null);
        var seen = new List<(string Path, string? Scheme)>();
        using var reader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(request =>
        {
            seen.Add((request.RequestUri!.AbsolutePath, request.Headers.Authorization?.Scheme));
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        })), scopes);

        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, "AzureDevOps", new("https://dev.azure.com/approved"));
        WorkspaceProviderConnection[] candidates =
        [
            connection,
            connection with { ServiceUrl = new Uri("https://dev.azure.com/other") },
            connection with { WorkspaceId = Guid.NewGuid() }
        ];
        foreach (WorkspaceProviderConnection candidate in candidates)
        {
            await Assert.ThrowsAsync<DesignerNotFoundException>(() => reader.ResolveAsync(candidate, "Project/Repo", Cancellation));
        }

        Assert.Equal(new[] { "Basic", null, null }, seen.Select(item => item.Scheme));
        Assert.StartsWith("/approved/", seen[0].Path, StringComparison.Ordinal);
        Assert.StartsWith("/other/", seen[1].Path, StringComparison.Ordinal);
    }

    /// <summary>
    /// Reports a refused credential as an outage and keeps an anonymous refusal hidden.
    /// </summary>
    [Theory]
    [InlineData("GitHub", "https://github.com", "EPIC_GITHUB_TOKEN", "owner/repository", HttpStatusCode.Unauthorized, "Bearer")]
    [InlineData("AzureDevOps", "https://dev.azure.com/approved", "EPIC_ADO_PAT", "Project/Repo", HttpStatusCode.Unauthorized, "Basic")]
    [InlineData("GitHub", "https://github.com", "EPIC_GITHUB_TOKEN", "owner/repository", HttpStatusCode.Forbidden, "Bearer")]
    [InlineData("AzureDevOps", "https://dev.azure.com/approved", "EPIC_ADO_PAT", "Project/Repo", HttpStatusCode.Forbidden, "Basic")]
    [EpicRequirement("designer-scoped-credentials")]
    public async Task RefusedCredential_ReportsTheSourceUnavailable(string provider, string endpoint, string variable, string locator,
        HttpStatusCode refusal, string scheme)
    {
        var workspace = Guid.NewGuid();
        var scopes = new ProviderCredentialScopes($"{workspace:D}={endpoint}", name => name == variable ? "expired-token" : null);
        var schemes = new List<string?>();
        using var reader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(request =>
        {
            schemes.Add(request.Headers.Authorization?.Scheme);
            return new HttpResponseMessage(refusal);
        })), scopes);
        var approved = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, provider, new(endpoint));

        await Assert.ThrowsAsync<DesignerSourceException>(() => reader.ResolveAsync(approved, locator, Cancellation));
        await Assert.ThrowsAsync<DesignerNotFoundException>(() =>
            reader.ResolveAsync(approved with { WorkspaceId = Guid.NewGuid() }, locator, Cancellation));
        Assert.Equal(new[] { scheme, null }, schemes);
    }

    /// <summary>
    /// Names the variable and the entry when the operator's approval list cannot be read, without repeating its value.
    /// </summary>
    [Theory]
    [InlineData("""[{"workspaceId":"workspace","serviceUrl":"https://github.com/"}]""", 1)]
    [InlineData("10000000-0000-0000-0000-000000000010", 1)]
    [InlineData("not-a-workspace=https://github.com", 1)]
    [InlineData("00000000-0000-0000-0000-000000000000=https://github.com", 1)]
    [InlineData("10000000-0000-0000-0000-000000000010=github.com", 1)]
    [InlineData("10000000-0000-0000-0000-000000000010=https://github.com/acme", 1)]
    [InlineData("10000000-0000-0000-0000-000000000010=https://github.com,10000000-0000-0000-0000-000000000010=https://example.com/secret", 2)]
    [EpicRequirement("designer-scoped-credentials")]
    public void MalformedScopes_NameTheVariableAndTheEntry(string configured, int entry)
    {
        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => new ProviderCredentialScopes(configured, _ => null));

        Assert.StartsWith($"EPIC_PROVIDER_CREDENTIAL_SCOPES entry {entry} is invalid.", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("acme", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Admits only GitHub and an Azure DevOps Services organization, and never keeps the host the caller wrote.
    /// </summary>
    [Theory]
    [InlineData("GitHub", "https://GitHub.com", "https://github.com/")]
    [InlineData("AzureDevOps", "https://dev.azure.com/Approved/", "https://dev.azure.com/approved/")]
    [InlineData("AzureDevOps", "https://approved.visualstudio.com", "https://dev.azure.com/approved/")]
    [InlineData("GitHub", "http://github.com", null)]
    [InlineData("GitHub", "https://github.com:8443", null)]
    [InlineData("GitHub", "https://token@github.com", null)]
    [InlineData("GitHub", "https://github.com/?next=1", null)]
    [InlineData("GitHub", "https://github.com/#fragment", null)]
    [InlineData("GitHub", "https://github.com/acme", null)]
    [InlineData("GitHub", "https://github.com.example.org", null)]
    [InlineData("GitHub", "https://dev.azure.com/approved", null)]
    [InlineData("AzureDevOps", "https://github.com", null)]
    [InlineData("AzureDevOps", "https://dev.azure.com", null)]
    [InlineData("AzureDevOps", "https://dev.azure.com/approved/project", null)]
    [InlineData("AzureDevOps", "https://approved.visualstudio.com/project", null)]
    [InlineData("AzureDevOps", "https://dev.azure.com//Approved//", "https://dev.azure.com/approved/")]
    [InlineData("AzureDevOps", "https://dev.azure.com/approved_team", null)]
    [InlineData("AzureDevOps", "https://dev.azure.com/approved%20team", null)]
    [InlineData("AzureDevOps", "https://approved.visualstudio.com//", null)]
    [InlineData("AzureDevOps", "https://approved.visualstudio.com.example.org", null)]
    [InlineData("AzureDevOps", "https://app.roved.visualstudio.com", null)]
    [InlineData("Bitbucket", "https://bitbucket.org", null)]
    [EpicRequirement("designer-scoped-credentials")]
    public void ProviderEndpoint_IsNormalizedToAKnownHostOrRejected(string provider, string address, string? normalized)
    {
        if (normalized is null)
        {
            Assert.Equal(WorkspaceProviderFailure.InvalidRequest, Assert.Throws<WorkspaceProviderException>(() =>
                HostedRepositoryReader.NormalizeEndpoint(provider, new Uri(address))).Failure);
            return;
        }

        Assert.Equal(normalized, HostedRepositoryReader.NormalizeEndpoint(provider, new Uri(address)).AbsoluteUri);
    }

    /// <summary>
    /// Gives a provider without a credential of its own public access only.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-scoped-credentials")]
    public void UnknownProvider_NeverReceivesAnotherProvidersCredential()
    {
        var workspace = Guid.NewGuid();
        var scopes = new ProviderCredentialScopes($"{workspace:D}=https://dev.azure.com/approved", _ => "synthetic-token");
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, "AzureDevOps", new("https://dev.azure.com/approved"));

        Assert.NotNull(scopes.For(connection));
        Assert.Null(scopes.For(connection with { Provider = "Bitbucket" }));
    }

    /// <summary>
    /// Proves that exact line endings and the last path change come from the requested commit through either provider.
    /// </summary>
    [Theory]
    [InlineData(true, "\r\n", "\r\n")]
    [InlineData(false, "\n", "\n")]
    [InlineData(true, "\r", "\r\n")]
    [InlineData(false, "\r", "\r")]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task EvidenceTransport_UsesPinnedFileAndPathHistory(bool github, string firstEnding, string secondEnding)
    {
        var workspace = Guid.NewGuid();
        var source = Guid.NewGuid();
        string provider = github ? "GitHub" : "AzureDevOps";
        var endpoint = new Uri(github ? "https://github.com" : "https://dev.azure.com/approved");
        string repositoryId = github ? "42" : "10000000-0000-0000-0000-000000000001";
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, provider, endpoint);
        string root = github ? $"/repositories/{repositoryId}" : $"/approved/_apis/git/repositories/{repositoryId}";
        var fileRoutes = new List<string>();
        byte[] contents = Encoding.UTF8.GetBytes($"  first{firstEnding}  second{secondEnding}third");
        using var reader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(request =>
            Respond(request, github, root, fileRoutes, contents))), new ProviderCredentialScopes(null, _ => null));
        var resolved = new ResolvedHostedRepository(new(github ? "github" : "ado", endpoint.AbsoluteUri, repositoryId), "owner/pricing",
            "pricing", new("https://github.com/owner/pricing.git"));

        Assert.Equal(Head, await reader.ReadHeadAsync(connection, resolved, RefName, Cancellation));
        var baseline = new GitSourceBaseline(source, RefName, Head, DateTimeOffset.UnixEpoch);
        CodeLocation[] evidence = await reader.ReadLocationsAsync(connection, resolved, baseline,
            [new(Path, 1, 2, "Explains pricing."), new(Path, 3, 3, "Finishes pricing.")], Cancellation);

        Assert.Equal($"  first{firstEnding}  second{secondEnding}", evidence[0].Excerpt);
        Assert.Equal("third", evidence[1].Excerpt);
        Assert.All(evidence, item =>
        {
            Assert.Equal(LastChange, item.LastChangedCommit);
            Assert.Equal(source, item.GitRepositorySourceId);
        });
        Assert.Single(fileRoutes);
    }

    /// <summary>
    /// Rejects oversized provider responses and signals rate limiting as an availability failure.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.OK)]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task ProviderFailures_ReportUnavailableWithinTheReadBudget(HttpStatusCode status)
    {
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        using var reader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(_ =>
            new HttpResponseMessage(status)
            {
                Content = new ByteArrayContent(new byte[HostedProviderHttp.ResponseLimit + 1])
            })), new ProviderCredentialScopes(null, _ => null));

        await Assert.ThrowsAsync<DesignerSourceException>(() => reader.ResolveAsync(connection, "owner/repository", Cancellation));
    }

    /// <summary>
    /// Tells a rate limit and a redirect apart from content that an anonymous caller may not see.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "X-RateLimit-Remaining", "0", true)]
    [InlineData(HttpStatusCode.Forbidden, "Retry-After", "60", true)]
    [InlineData(HttpStatusCode.Forbidden, "X-RateLimit-Remaining", "12", false)]
    [InlineData(HttpStatusCode.MovedPermanently, "Location", "https://api.github.com/repositories/42", true)]
    [InlineData(HttpStatusCode.InternalServerError, "X-Request-Id", "1", true)]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task AnonymousRefusal_IsHiddenUnlessTheProviderSignalsAnOutage(HttpStatusCode status, string header, string value, bool outage)
    {
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        using var reader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(_ =>
        {
            var response = new HttpResponseMessage(status);
            response.Headers.TryAddWithoutValidation(header, value);
            return response;
        })), new ProviderCredentialScopes(null, _ => null));

        Task Resolve() => reader.ResolveAsync(connection, "owner/repository", Cancellation);
        if (outage)
        {
            await Assert.ThrowsAsync<DesignerSourceException>(Resolve);
        }
        else
        {
            await Assert.ThrowsAsync<DesignerNotFoundException>(Resolve);
        }
    }

    /// <summary>
    /// Reads the pinned commit and each directory once for all files of one inspection.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task GitHubInspection_ReadsTheSharedCommitAndTreesOnce()
    {
        const string otherBlob = "6666666666666666666666666666666666666666";
        const string root = "/repositories/42";
        var routes = new List<string>();
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        var repository = new ResolvedHostedRepository(new("github", "https://github.com/owner", "42"), "owner/pricing", "pricing",
            new("https://github.com/owner/pricing.git"));
        using var reader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(request =>
        {
            routes.Add(request.RequestUri!.AbsolutePath[root.Length..]);
            return Respond(request, github: true, root, siblingBlob: otherBlob);
        })), new ProviderCredentialScopes(null, _ => null));

        CodeLocation[] evidence = await reader.ReadLocationsAsync(connection, repository,
            new(Guid.NewGuid(), RefName, Head, DateTimeOffset.UnixEpoch),
            [new(Path, 1, 1, "Prices."), new("src/Order.cs", 2, 2, "Orders."), new(Path, 3, 3, "Totals.")], Cancellation);

        Assert.Equal(["  first\r\n", "  second\r\n", "third"], evidence.Select(item => item.Excerpt));
        Assert.Single(routes, route => route == $"/git/commits/{Head}");
        Assert.Single(routes, route => route == $"/git/trees/{RootTree}");
        Assert.Single(routes, route => route == $"/git/trees/{ChildTree}");
        Assert.Equal([$"/git/blobs/{Blob}", $"/git/blobs/{otherBlob}"], routes.Where(route => route.StartsWith("/git/blobs/", StringComparison.Ordinal)));
        Assert.Equal(7, routes.Count);
    }

    /// <summary>
    /// Stops an inspection whose excerpts together exceed the limit, although every file is within its own limit.
    /// </summary>
    [Theory]
    [InlineData('x', 2047)]
    [InlineData('é', 1023)]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task Inspection_RejectsExcerptsBeyondTheTotalLimit(char character, int lineContentLength)
    {
        string line = new string(character, lineContentLength) + "\n";
        byte[] contents = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(line, 600)));
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        var repository = new ResolvedHostedRepository(new("github", "https://github.com/owner", "42"), "owner/pricing", "pricing",
            new("https://github.com/owner/pricing.git"));
        using var reader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(request =>
            Respond(request, true, "/repositories/42", [], contents))), new ProviderCredentialScopes(null, _ => null));
        var baseline = new GitSourceBaseline(Guid.NewGuid(), RefName, Head, DateTimeOffset.UnixEpoch);

        CodeLocation excerpt = Assert.Single(await reader.ReadLocationsAsync(connection, repository, baseline,
            [new(Path, 1, 500, "")], Cancellation));
        Assert.Equal(500 * Encoding.UTF8.GetByteCount(line), Encoding.UTF8.GetByteCount(excerpt.Excerpt));
        await Assert.ThrowsAsync<DesignerValidationException>(() => reader.ReadLocationsAsync(connection, repository, baseline,
            [new(Path, 1, 500, ""), new(Path, 501, 520, "")], Cancellation));
        await Assert.ThrowsAsync<DesignerValidationException>(() => reader.ReadLocationsAsync(connection, repository, baseline,
            [new(Path, 601, 601, "")], Cancellation));
    }

    /// <summary>
    /// Refuses archive entries that are ambiguous, not regular files, too large or not text.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-archive-evidence")]
    public async Task ArchiveEntry_MustBeOneBoundedRegularTextFile()
    {
        byte[] package = Package(archive =>
        {
            Add(archive, "Src/Twice.yaml", "first"u8.ToArray());
            Add(archive, "Src\\Twice.yaml", "second"u8.ToArray());
            archive.CreateEntry("Src/Folder/");
            Add(archive, "Src/DosFolder.yaml", "directory"u8.ToArray()).ExternalAttributes = 0x10;
            Add(archive, "Src/UnixFolder.yaml", "directory"u8.ToArray()).ExternalAttributes = 0x40000000;
            Add(archive, "Src/Pipe.yaml", "pipe"u8.ToArray()).ExternalAttributes = 0x10000000;
            Add(archive, "Src/Regular.yaml", "Visible: true"u8.ToArray()).ExternalAttributes = unchecked((int)0x80000000);
            Add(archive, "Src/Link.yaml", "Src/Twice.yaml"u8.ToArray()).ExternalAttributes = unchecked((int)0xA1FF0000);
            Add(archive, "Src/Large.yaml", new byte[HostedGitSource.FileLimit + 1]);
            Add(archive, "Src/Binary.yaml", [0x41, 0x00, 0x42]);
            Add(archive, "Src/Latin.yaml", [0x41, 0xE9, 0x42]);
            Add(archive, "Src/Text.yaml", "Visible: true"u8.ToArray());
        });

        using var source = new GitEvidenceText(package);
        Assert.Equal("Visible: true", await source.ReadAsync("Src/Text.yaml", Cancellation));
        Assert.Equal("Visible: true", await source.ReadAsync("Src/Regular.yaml", Cancellation));
        foreach (string entry in new[] { "Src/Twice.yaml", "Src/Folder/", "Src/DosFolder.yaml", "Src/UnixFolder.yaml", "Src/Pipe.yaml", "Src/Link.yaml", "Src/Large.yaml", "Src/Binary.yaml", "Src/Latin.yaml", "Src/Missing.yaml" })
        {
            await Assert.ThrowsAsync<DesignerValidationException>(() => source.ReadAsync(entry, Cancellation));
        }

        using var invalid = new GitEvidenceText("not an archive"u8.ToArray());
        await Assert.ThrowsAsync<DesignerValidationException>(() => invalid.ReadAsync("Src/Text.yaml", Cancellation));

        static ZipArchiveEntry Add(ZipArchive archive, string name, byte[] contents)
        {
            ZipArchiveEntry entry = archive.CreateEntry(name);
            using Stream stream = entry.Open();
            stream.Write(contents);
            return entry;
        }

        static byte[] Package(Action<ZipArchive> fill)
        {
            using var bytes = new MemoryStream();
            using (var archive = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
            {
                fill(archive);
            }

            return bytes.ToArray();
        }
    }

    /// <summary>
    /// Maps wrong metadata shapes without aborting otherwise usable source reads.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-hosted-evidence")]
    public async Task MalformedProviderMetadata_ReportsSourceUnavailable()
    {
        var github = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        using (var reader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id":"42","name":"pricing","owner":{"login":"owner"}}""") })),
            new ProviderCredentialScopes(null, _ => null)))
        {
            await Assert.ThrowsAsync<DesignerSourceException>(() => reader.ResolveAsync(github, "owner/pricing", Cancellation));
        }

        using (var reader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(request =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri!.AbsolutePath == "/repos/owner/pricing"
                    ? """{"id":42,"name":"pricing","owner":{"login":"owner"}}"""
                    : "{}")
            })), new ProviderCredentialScopes(null, _ => null)))
        {
            await Assert.ThrowsAsync<DesignerSourceException>(() => reader.ResolveAsync(github, "owner/pricing", Cancellation));
        }

        var ado = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "AzureDevOps", new("https://dev.azure.com/approved"));
        var adoSource = new ResolvedHostedRepository(new("ado", ado.ServiceUrl.AbsoluteUri, "10000000-0000-0000-0000-000000000001"),
            "Sales/Pricing", "Pricing", new("https://dev.azure.com/approved/Sales/_git/Pricing"));
        using (var reader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"value":{}}""") })),
            new ProviderCredentialScopes(null, _ => null)))
        {
            await Assert.ThrowsAsync<DesignerSourceException>(() => reader.ReadHeadAsync(ado, adoSource, RefName, Cancellation));
        }

        var gitHubSource = new ResolvedHostedRepository(new("github", "https://github.com/owner", "42"),
            "owner/pricing", "pricing", new("https://github.com/owner/pricing.git"));
        using var gitReader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(request =>
            request.RequestUri!.AbsolutePath.EndsWith($"/git/trees/{RootTree}", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"tree":{}}""") }
                : Respond(request, true, "/repositories/42", []))), new ProviderCredentialScopes(null, _ => null));

        await Assert.ThrowsAsync<DesignerSourceException>(() => gitReader.ReadLocationsAsync(github, gitHubSource,
            new(Guid.NewGuid(), RefName, Head, DateTimeOffset.UnixEpoch), [new(Path, 1, 1, "")], Cancellation));
    }

    /// <summary>
    /// Identifies the unavailable source and the reason a successful provider response was rejected.
    /// </summary>
    [Theory]
    [InlineData("{", "The provider returned invalid metadata.")]
    [InlineData("""{"owner":{"login":"owner"},"name":"pricing"}""", "The provider returned incomplete repository metadata.")]
    [EpicRequirement("designer-hosted-evidence")]
    public async Task InvalidSourceMetadata_LogsOnlyTheSourceAndValidationReason(string payload, string reason)
    {
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        var source = new GitRepositorySource(Guid.NewGuid(), connection.WorkspaceId, connection.Id, "github",
            "https://github.com/owner", "42", "owner/pricing", "pricing");
        using var reader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(request =>
        {
            Assert.Equal("/repositories/42", request.RequestUri!.AbsolutePath);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) };
        })), new ProviderCredentialScopes(null, _ => null));
        var diagnostics = new MetadataDiagnostics();
        var access = new HostedSourceAccess(new SingleConnection(connection), reader.Source, diagnostics);

        HostedSourceAccess.VisibleSources visible = await access.VisibleAsync([source], Cancellation);

        Assert.Empty(visible.Sources);
        Assert.True(visible.EvidenceUnavailable);
        Assert.Equal((source.Id, source.Provider, reason), Assert.Single(diagnostics.Rejections));
    }

    /// <summary>
    /// Reads pinned YAML from an archive and retains the tracked file's last change.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-archive-evidence")]
    public async Task EvidenceTransport_UsesTheExactArchiveEntryAndThePackageHistory()
    {
        const string entry = "Src/SignQuote.pa.yaml";
        const string other = "Src/Other.pa.yaml";
        using var bytes = new MemoryStream();
        using (var archive = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            await using (Stream contents = archive.CreateEntry(entry.Replace('/', '\\')).Open())
            {
                await contents.WriteAsync("ValidationState: =IsMatch(IBAN)\rVisible: =ValidationState.None\r\n"u8.ToArray(), Cancellation);
            }

            await using Stream otherContents = archive.CreateEntry(other).Open();
            await otherContents.WriteAsync("Visible: =true"u8.ToArray(), Cancellation);
        }

        const string repository = "10000000-0000-0000-0000-000000000001";
        var files = new List<string>();
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "AzureDevOps", new("https://dev.azure.com/approved"));
        var source = new ResolvedHostedRepository(new("ado", connection.ServiceUrl.AbsoluteUri, repository),
            "Sales/Pricing", "Pricing", new("https://dev.azure.com/approved/Sales/_git/Pricing"));
        var baseline = new GitSourceBaseline(Guid.NewGuid(), RefName, Head, DateTimeOffset.UnixEpoch);
        byte[] package = bytes.ToArray();
        using var reader = new GitSourceOverProviders(new HttpClient(new CallbackHandler(request =>
            Respond(request, false, $"/approved/_apis/git/repositories/{repository}", files, package))),
            new ProviderCredentialScopes(null, _ => null));

        CodeLocation[] result = await reader.ReadLocationsAsync(connection, source, baseline,
            [new(Path, 1, 1, "", entry), new(Path, 1, 1, "", other), new(Path, 2, 2, "", entry)], Cancellation);
        Assert.Equal(["ValidationState: =IsMatch(IBAN)\r", "Visible: =true", "Visible: =ValidationState.None\r\n"],
            result.Select(location => location.Excerpt));
        Assert.Equal([entry, other, entry], result.Select(location => location.ArchiveEntryPath));
        Assert.All(result, location =>
        {
            Assert.Equal(LastChange, location.LastChangedCommit);
            Assert.Equal(Path, location.RelativePath);
        });
        Assert.Single(files);
        await Assert.ThrowsAsync<DesignerValidationException>(() => reader.ReadLocationsAsync(connection, source, baseline,
            [new(Path, 1, 1, "", "src/SignQuote.pa.yaml")], Cancellation));
    }

    private static HttpResponseMessage Respond(HttpRequestMessage request, bool github, string root, List<string>? files = null,
        byte[]? bytes = null, string? siblingBlob = null)
    {
        Uri url = request.RequestUri!;
        Assert.StartsWith(root, url.AbsolutePath, StringComparison.Ordinal);
        string path = url.AbsolutePath[root.Length..];
        string query = Uri.UnescapeDataString(url.Query);
        if (path == $"/git/blobs/{Blob}" || path == $"/blobs/{Blob}"
            || github && siblingBlob is not null && path == $"/git/blobs/{siblingBlob}")
        {
            files?.Add(path);
            Assert.Equal(github ? "application/vnd.github.raw+json" : "application/octet-stream",
                Assert.Single(request.Headers.Accept).MediaType);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes ?? Encoding.UTF8.GetBytes(File)) };
        }

        string sibling = siblingBlob is null ? "" : $$$""",{"path":"Order.cs","type":"blob","mode":"100755","sha":"{{{siblingBlob}}}"}""";
        string response = path switch
        {
            "/git/ref/heads/main" when github => $$$"""{"ref":"{{{RefName}}}","object":{"sha":"{{{Head}}}"}}""",
            "/refs" when !github && query.Contains("filter=heads/main", StringComparison.Ordinal) =>
                $$$"""{"value":[{"name":"refs/heads/main-extra","objectId":"{{{LastChange}}}"},{"name":"{{{RefName}}}","objectId":"{{{Head}}}"}]}""",
            var commitPath when github && commitPath == $"/git/commits/{Head}" => $$$"""{"sha":"{{{Head}}}","tree":{"sha":"{{{RootTree}}}"}}""",
            var treePath when github && treePath == $"/git/trees/{RootTree}" =>
                $$$"""{"tree":[{"path":"src","type":"tree","mode":"040000","sha":"{{{ChildTree}}}"}]}""",
            var treePath when github && treePath == $"/git/trees/{ChildTree}" =>
                $$$"""{"tree":[{"path":"Quote.cs","type":"blob","mode":"100644","sha":"{{{Blob}}}"}{{{sibling}}}]}""",
            "/items" when !github && query.Contains($"versionDescriptor.version={Head}&versionDescriptor.versionType=commit", StringComparison.Ordinal)
                && query.Contains($"path=/{Path}", StringComparison.Ordinal) =>
                $$$"""{"path":"/{{{Path}}}","gitObjectType":"blob","objectId":"{{{Blob}}}","isSymLink":false}""",
            "/commits" when github && (query == $"?sha={Head}&path={Path}&per_page=1"
                || siblingBlob is not null && query == $"?sha={Head}&path=src/Order.cs&per_page=1") =>
                $$$"""[{"sha":"{{{LastChange}}}"}]""",
            "/commits" when !github && query.Contains($"searchCriteria.itemPath=/{Path}&searchCriteria.itemVersion.version={Head}", StringComparison.Ordinal)
                && query.Contains("searchCriteria.historyMode=simplifiedHistory&$top=1", StringComparison.Ordinal) =>
                $$$"""{"value":[{"commitId":"{{{LastChange}}}"}]}""",
            _ => throw new InvalidOperationException($"Unexpected provider route {url.PathAndQuery}.")
        };
        return new(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
    }

    /// <summary>
    /// Rejects foreign locators before a credential can leave the selected connection.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-scoped-work-item-provider")]
    public async Task AzureBoards_ResolvesCanonicalIdTitleAndUrlWithinTheApprovedConnection()
    {
        var workspace = Guid.NewGuid();
        var scopes = new ProviderCredentialScopes($"{workspace:D}=https://dev.azure.com/approved", _ => "synthetic-token");
        int requests = 0;
        using var http = new HostedProviderHttp(new HttpClient(new CallbackHandler(request =>
        {
            requests++;
            Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
            Assert.Equal("/approved/_apis/wit/workitems/42", request.RequestUri!.AbsolutePath);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":42,"fields":{"System.Title":"Confirm quote","System.TeamProject":"Sales Team"}}""",
                    Encoding.UTF8, "application/json")
            };
        })), scopes);
        var provider = new AdoWorkItemProvider(http);
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, "AzureDevOps", new("https://dev.azure.com/approved"));

        await Assert.ThrowsAsync<WorkspaceProviderException>(() =>
            provider.ResolveAsync(connection, "https://dev.azure.com/foreign/Sales/_workitems/edit/42", Cancellation));
        await Assert.ThrowsAsync<WorkspaceProviderException>(() =>
            provider.ResolveAsync(connection, "https://dev.azure.com@foreign.example/Sales/_workitems/edit/42", Cancellation));
        Assert.Equal(0, requests);

        WorkspaceWorkItem byNumber = await provider.ResolveAsync(connection, "42", Cancellation);
        WorkspaceWorkItem byUrl = await provider.ResolveAsync(connection, "https://approved.visualstudio.com/Sales/_workitems/edit/0042", Cancellation);
        Assert.Equal(byNumber, byUrl);
        Assert.Equal("42", byUrl.ExternalId);
        Assert.Equal("approved", byUrl.Organization);
        Assert.Equal("Confirm quote", byUrl.Title);
        Assert.Equal("https://dev.azure.com/approved/Sales%20Team/_workitems/edit/42", byUrl.Url.AbsoluteUri);
        Assert.Equal(2, requests);
    }

    /// <summary>
    /// The production composition: Designer's evidence capture over the Workspace provider reader.
    /// </summary>
    private sealed class GitSourceOverProviders(HttpClient client, ProviderCredentialScopes scopes) : IDisposable
    {
        private readonly HostedRepositoryReader _provider = new(client, scopes);

        public HostedGitSource Source => new(_provider);

        public Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken) =>
            Source.ResolveAsync(connection, locator, cancellationToken);

        public Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName,
            CancellationToken cancellationToken) => Source.ReadHeadAsync(connection, repository, refName, cancellationToken);

        public Task<CodeLocation[]> ReadLocationsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository,
            GitSourceBaseline baseline, CodeLocationInput[] locations, CancellationToken cancellationToken) =>
            Source.ReadLocationsAsync(connection, repository, baseline, locations, cancellationToken);

        public void Dispose() => _provider.Dispose();
    }

    private sealed class SingleConnection(WorkspaceProviderConnection connection) : IWorkspaceProviderConnections
    {
        public WorkspaceProviderConnection[] List(Guid workspaceId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public WorkspaceProviderConnection? Find(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken) =>
            connection.WorkspaceId == workspaceId && connection.Id == connectionId ? connection : null;

        public WorkspaceProviderConnection? Register(Guid workspaceId, string provider, Uri serviceUrl, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class MetadataDiagnostics : IDesignerDiagnostics
    {
        public ConcurrentQueue<(Guid SourceId, string Provider, string Reason)> Rejections { get; } = new();

        public void ProviderBudgetExpired(string check, int completed, int requested) { }

        public void ProviderMetadataRejected(Guid sourceId, string provider, string reason) =>
            Rejections.Enqueue((sourceId, provider, reason));
    }

    private sealed class CallbackHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
