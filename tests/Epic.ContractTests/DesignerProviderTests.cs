using System.IO.Compression;
using System.Net;
using System.Text;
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
        using var reader = new HostedRepositoryReader(new HttpClient(new CallbackHandler(request =>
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
            WorkspaceProviderException failure = await Assert.ThrowsAsync<WorkspaceProviderException>(() =>
                reader.ResolveAsync(candidate, "Project/Repo", Cancellation));
            Assert.Equal(WorkspaceProviderFailure.NotFound, failure.Failure);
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
        using var reader = new HostedRepositoryReader(new HttpClient(new CallbackHandler(request =>
        {
            schemes.Add(request.Headers.Authorization?.Scheme);
            return new HttpResponseMessage(refusal);
        })), scopes);
        var approved = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, provider, new(endpoint));

        WorkspaceProviderException unavailable = await Assert.ThrowsAsync<WorkspaceProviderException>(() =>
            reader.ResolveAsync(approved, locator, Cancellation));
        Assert.Equal(WorkspaceProviderFailure.Unavailable, unavailable.Failure);
        WorkspaceProviderException hidden = await Assert.ThrowsAsync<WorkspaceProviderException>(() =>
            reader.ResolveAsync(approved with { WorkspaceId = Guid.NewGuid() }, locator, Cancellation));
        Assert.Equal(WorkspaceProviderFailure.NotFound, hidden.Failure);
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
        Assert.Equal("Confirm quote", byUrl.Title);
        Assert.Equal("https://dev.azure.com/approved/Sales%20Team/_workitems/edit/42", byUrl.Url.AbsoluteUri);
        Assert.Equal(2, requests);
    }

    private sealed class CallbackHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
