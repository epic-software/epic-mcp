using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Epic.Configuration;
using Epic.Connectors.Ado.Settings;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Modules.Workspace;
using Epic.Providers.Http;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Epic.Workspace.Data.Providers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.ContractTests;

/// <summary>
/// Exercises the actual provider transport and its credential boundary without live credentials.
/// </summary>
public sealed class DesignerProviderTests
{
    private static Func<string, Uri, Uri> Sut => HostedRepositoryReader.NormalizeEndpoint;

    private const string Head = "1111111111111111111111111111111111111111";
    private const string RootTree = "2222222222222222222222222222222222222222";
    private const string ChildTree = "3333333333333333333333333333333333333333";
    private const string Blob = "4444444444444444444444444444444444444444";
    private const string LastChange = "5555555555555555555555555555555555555555";
    private const string RefName = "refs/heads/main";
    private const string Path = "src/Quote.cs";
    private const string File = "  first\r\n  second\r\nthird";
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    [EpicRequirement("designer-scoped-credentials")]
    [Property("Requirement", "provider-access-ownership")]
    public async Task WorkspaceAndReviews_ShareTheGitHubPipelineWithSeparateGrants()
    {
        var approved = Guid.NewGuid();
        const string secret = "provider-secret-sentinel";
        const string remoteBody = "provider-response-sentinel";
        var sends = new List<(string? Auth, string? Version, string Agent)>();
        var spans = new ConcurrentQueue<Activity>();
        var log = new CapturedProviderLog();
        bool allowReads = false;
        var files = new List<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Epic.Connectors.GitHub",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = spans.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        using Activity trace = new Activity("test-provider-boundary").SetIdFormat(ActivityIdFormat.W3C).Start();
        using var endpoint = new CallbackHandler(async request =>
        {
            sends.Add((request.Headers.Authorization?.Parameter,
                request.Headers.GetValues("X-GitHub-Api-Version").Single(), request.Headers.UserAgent.ToString()));
            string path = request.RequestUri!.AbsolutePath;
            if (allowReads && path == "/repos/owner/repository")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        {"id":42,"name":"repository","owner":{"login":"owner"},"private":true,"visibility":"private",
                         "has_issues":true,"archived":false,"html_url":"https://github.com/owner/repository"}
                        """)
                };
            }
            if (allowReads && path == "/repositories/42/branches")
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") };
            }
            return path.EndsWith("/pulls", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") }
                : allowReads ? await Respond(request, true, "/repositories/42", files, Encoding.UTF8.GetBytes(File))
                : new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent(remoteBody) };
        });
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(log));
        services.ConfigureHttpClientDefaults(builder => builder.ConfigureHttpClient(client =>
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "ambient-credential")));
        services.AddSingleton<IProviderCredentials>(new ProviderCredentials($"{approved:D}=https://github.com", _ => secret));
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(services);
        services.UseScriptedProvider(ProviderEndpoint.GitHub, () => endpoint);
        using ServiceProvider provider = services.BuildServiceProvider();
        PullRequestProviderRegistration reviews = provider.GetServices<PullRequestProviderRegistration>()
            .Single(candidate => candidate.HandlesOrigin("https://github.com/owner/repository"));
        IWorkspaceHostedRepositories workspace = provider.GetRequiredService<IWorkspaceHostedRepositories>();
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), approved, "GitHub", new("https://github.com"));

        await Assert.That(await reviews.Queries.ListActiveAsync("https://github.com/owner/repository", Cancellation)).IsEmpty();
        WorkspaceProviderException denied = (await Assert.That(() => workspace.ResolveAsync(connection, "owner/repository", Cancellation))
            .ThrowsExactly<WorkspaceProviderException>())!;
        WorkspaceProviderException hidden = (await Assert.That(() => workspace.ResolveAsync(connection with { WorkspaceId = Guid.NewGuid() },
            "owner/repository", Cancellation)).ThrowsExactly<WorkspaceProviderException>())!;

        await Assert.That(denied.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(hidden.Failure).IsEqualTo(WorkspaceProviderFailure.NotFound);
        await Assert.That(sends.Select(send => send.Auth)).IsEquivalentTo(new[] { secret, secret, null }, CollectionOrdering.Matching);
        await Assert.That(sends.Select(send => send.Version).Distinct()).HasSingleItem();
        await Assert.That(sends.Select(send => send.Agent).Distinct()).HasSingleItem();
        allowReads = true;
        ResolvedHostedRepository resolved = await workspace.ResolveAsync(connection, "owner/repository", Cancellation);
        _ = await provider.GetServices<IssueProviderRegistration>().Single().Issues.ResolveTargetAsync("https://github.com/owner/repository", Cancellation);
        HostedFile[] evidence = await workspace.ReadFilesAsync(connection, resolved, Head, [new(Path, 1024)], Cancellation);
        await Assert.That((await Assert.That(evidence).HasSingleItem()).LastChangedCommit).IsEqualTo(LastChange);
        await Assert.That(files).IsNotEmpty();
        await Assert.That(sends.Skip(3).All(send => send.Auth == secret)).IsTrue();

        Activity[] operations = spans.Where(span => span.TraceId == trace.TraceId).ToArray();
        await Assert.That(operations.Length).IsEqualTo(sends.Count);
        await Assert.That(operations.Count(span => span.GetTagItem("http.route") is "repos/{owner}/{repo}")).IsEqualTo(4);
        await Assert.That(log.Messages.Any(message => message.Contains("repos/{owner}/{repo}", StringComparison.Ordinal))).IsTrue();
        string diagnostics = string.Join("\n", log.Messages.Concat(operations.SelectMany(span =>
            span.Tags.Select(tag => tag.Value).Prepend(span.DisplayName))));
        await Assert.That(diagnostics).DoesNotContain(secret, StringComparison.Ordinal);
        await Assert.That(diagnostics).DoesNotContain(remoteBody, StringComparison.Ordinal);
        await Assert.That(diagnostics).DoesNotContain("/owner/repository", StringComparison.Ordinal);
    }

    [Test]
    [EpicRequirement("designer-scoped-work-item-provider")]
    [Property("Requirement", "provider-access-ownership")]
    [Arguments(HttpStatusCode.TooManyRequests)]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    public async Task HostedWorkItemAndSdkReport_ShareTheAzureDevOpsPipeline(HttpStatusCode status)
    {
        var workspace = Guid.NewGuid();
        var organization = new Uri("https://dev.azure.com/northwind");
        const string token = "synthetic-ado-token";
        var sends = new List<(string Route, string? Auth, string Agent)>();
        using var endpoint = new CallbackHandler(request =>
        {
            string path = request.RequestUri!.AbsolutePath;
            sends.Add((path, request.Headers.Authorization?.ToString(), request.Headers.UserAgent.ToString()));
            if (path.EndsWith("/connectionData", StringComparison.OrdinalIgnoreCase))
            {
                var response = new HttpResponseMessage(status)
                {
                    RequestMessage = request,
                    Content = new StringContent("{}", Encoding.UTF8, "application/json")
                };
                response.Headers.TryAddWithoutValidation("Retry-After", "60");
                return response;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent("""{"id":42,"fields":{"System.Title":"Check shared access","System.TeamProject":"Sales"}}""",
                    Encoding.UTF8, "application/json")
            };
        });
        var services = new ServiceCollection();
        services.AddSingleton<IProviderCredentials>(new ProviderCredentials($"{workspace:D}={organization}", _ => token));
        services.AddSingleton<IAdoSettingsService>(new WorkItemSettings(organization));
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(services);
        services.UseScriptedProvider(ProviderEndpoint.AzureDevOps, () => endpoint);
        using ServiceProvider provider = services.BuildServiceProvider();
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, "AzureDevOps", organization);

        WorkspaceWorkItem item = await provider.GetRequiredService<IWorkspaceWorkItemProvider>().ResolveAsync(connection, "42", Cancellation);
        WorkItemReportAccessException failure = (await Assert.That(() => provider.GetRequiredService<IWorkItemReportService>()
            .GenerateReportAsync(42, Cancellation)).ThrowsExactly<WorkItemReportAccessException>())!;

        await Assert.That(item.Title).IsEqualTo("Check shared access");
        await Assert.That(failure.Message).Contains("60 seconds", StringComparison.Ordinal);
        await Assert.That(sends.Select(send => send.Route)).IsEquivalentTo(new[]
        {
            "/northwind/_apis/wit/workitems/42",
            "/northwind/_apis/connectionData"
        }, CollectionOrdering.Matching);
        string auth = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + token));
        await Assert.That(sends.Select(send => send.Auth)).IsEquivalentTo(new string?[] { auth, auth }, CollectionOrdering.Matching);
        await Assert.That(sends[0].Agent).Contains("Epic.Connectors.Ado");
        await Assert.That(sends[1].Agent).Contains("VSServices");
    }

    [Test]
    [EpicRequirement("designer-scoped-work-item-provider")]
    public async Task AzureProxyFailure_IsUnavailableAndKeepsTransportErrorsOutOfLogs()
    {
        const string sentinel = "provider-network-sentinel";
        var log = new CapturedProviderLog();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(log));
        services.AddSingleton<IProviderCredentials>(new ProviderCredentials(null, _ => null));
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(services);
        using var endpoint = new CallbackHandler((HttpRequestMessage _) => Task.FromException<HttpResponseMessage>(
            new HttpRequestException(sentinel, null, HttpStatusCode.ProxyAuthenticationRequired)));
        services.UseScriptedProvider(ProviderEndpoint.AzureDevOps, () => endpoint);
        using ServiceProvider provider = services.BuildServiceProvider();
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "AzureDevOps",
            new Uri("https://dev.azure.com/northwind"));

        WorkspaceProviderException error = (await Assert.That(() => provider.GetRequiredService<IWorkspaceWorkItemProvider>()
            .ResolveAsync(connection, "42", Cancellation)).ThrowsExactly<WorkspaceProviderException>())!;

        await Assert.That(error.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(string.Join("\n", log.Messages)).DoesNotContain(sentinel, StringComparison.Ordinal);
        await Assert.That(error.ToString()).DoesNotContain(sentinel, StringComparison.Ordinal);
    }

    internal sealed class WorkItemSettings(Uri organization) : IAdoSettingsService
    {
        public ValueTask<AdoSettings> GetSettingsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new AdoSettings(organization, string.Empty));

        public ValueTask<AdoSettings> SaveSettingsAsync(Uri? organizationUrl, string commentWritingStyle, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The read scenario does not update settings.");
    }

    internal sealed class CapturedProviderLog : ILoggerProvider, ILogger
    {
        internal ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Enqueue(formatter(state, exception) + exception);
        public void Dispose() { }
    }

    /// <summary>
    /// Accepts an empty blob only when the provider confirms a full response.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.OK)]
    [Arguments(HttpStatusCode.NoContent)]
    [Arguments(HttpStatusCode.PartialContent)]
    [EpicRequirement("designer-complete-hosted-reads")]
    public async Task BlobRead_RequiresCompleteResponse(HttpStatusCode status)
    {
        // Arrange
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        ProviderCredentialRequest read = HostedReadAccess.Code(connection, "42");
        var route = new HostedProviderRoute(new Uri("https://api.github.com/repositories/42/git/blobs/example"), "/repositories/{id}/git/blobs/{sha}");

        // Act
        using var providers = new HostedTestServices(new CallbackHandler(_ => new HttpResponseMessage(status)
        {
            Content = new ByteArrayContent(status == HttpStatusCode.PartialContent ? [(byte)65] : [])
        }), new ProviderCredentials(null, _ => null));
        HostedProviderHttp http = providers.GitHubHttp;

        // Assert
        if (status == HttpStatusCode.OK)
        {
            await Assert.That(await http.BlobAsync(read, route, "application/vnd.github.raw+json", 32, Cancellation)).IsEmpty();
        }
        else
        {
            WorkspaceProviderException failure = (await Assert.That(() =>
                http.BlobAsync(read, route, "application/vnd.github.raw+json", 32, Cancellation)).ThrowsExactly<WorkspaceProviderException>())!;
            await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        }
    }

    /// <summary>
    /// Distinguishes a secondary throttle from an anonymous refusal even without retry headers.
    /// </summary>
    [Test]
    [Arguments("""{"message":"You have exceeded a secondary rate limit."}""", false, WorkspaceProviderFailure.Unavailable)]
    [Arguments("""{"message":"Resource not accessible."}""", false, WorkspaceProviderFailure.NotFound)]
    [Arguments("{", false, WorkspaceProviderFailure.NotFound)]
    [Arguments("""{"message":"You have exceeded a secondary rate limit."}""", true, WorkspaceProviderFailure.NotFound)]
    [EpicRequirement("designer-github-secondary-throttling")]
    public async Task AnonymousGitHubForbidden_RecognizesOnlyABoundedThrottleMessage(string body, bool oversized,
        WorkspaceProviderFailure expected)
    {
        // Arrange

        // Act
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));

        // Assert
        using var providers = new HostedTestServices(new CallbackHandler(async request =>
        {
            await Assert.That(request.Headers.Authorization).IsNull();
            var response = new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent(oversized ? body.PadRight(32 * 1024) : body, Encoding.UTF8, "application/json")
            };
            response.Headers.Add("X-RateLimit-Remaining", "11");
            return response;
        }), new ProviderCredentials(null, _ => null));
        HostedRepositoryReader reader = providers.Reader;

        WorkspaceProviderException failure = (await Assert.That(() =>
            reader.ResolveAsync(connection, "owner/repository", Cancellation)).ThrowsExactly<WorkspaceProviderException>())!;
        await Assert.That(failure.Failure).IsEqualTo(expected);
    }

    /// <summary>
    /// Requires an exact Azure Repos match or a complete search before deciding whether a ref exists.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.OK, true, null, null)]
    [Arguments(HttpStatusCode.OK, false, null, WorkspaceProviderFailure.NotFound)]
    [Arguments(HttpStatusCode.NotFound, false, null, WorkspaceProviderFailure.Unavailable)]
    [Arguments(HttpStatusCode.PartialContent, true, null, WorkspaceProviderFailure.Unavailable)]
    [Arguments(HttpStatusCode.OK, false, "next+page&check", WorkspaceProviderFailure.Unavailable)]
    [EpicRequirement("designer-complete-hosted-reads")]
    public async Task AzureReposHead_FollowsContinuationUntilExactMatchOrExhaustion(HttpStatusCode finalStatus, bool exact,
        string? finalToken, WorkspaceProviderFailure? expectedFailure)
    {
        // Arrange
        const string continuation = "next+page&check";
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = AzureRepo();

        // Act
        var queries = new List<string>();

        // Assert
        using var providers = new HostedTestServices(new CallbackHandler(async request =>
        {
            queries.Add(request.RequestUri!.Query);
            await Assert.That(queries.Count).IsBetween(1, 2);
            return queries.Count == 1
                ? RefPage(HttpStatusCode.OK, false, continuation)
                : RefPage(finalStatus, exact, finalToken);
        }), new ProviderCredentials(null, _ => null));
        HostedRepositoryReader reader = providers.Reader;

        if (expectedFailure is { } expected)
        {
            WorkspaceProviderException failure = (await Assert.That(() =>
                reader.ReadHeadAsync(connection, repository, "refs/heads/main", Cancellation)).ThrowsExactly<WorkspaceProviderException>())!;
            await Assert.That(failure.Failure).IsEqualTo(expected);
        }
        else
        {
            await Assert.That(await reader.ReadHeadAsync(connection, repository, "refs/heads/main", Cancellation)).IsEqualTo("0123456789abcdef0123456789abcdef01234567");
        }

        await Assert.That(queries.Count).IsEqualTo(2);
        foreach (var query in queries)
        {
            await Assert.That(query).Contains("filter=heads%2Fmain", StringComparison.Ordinal);
        }
        await Assert.That(queries[0]).DoesNotContain("continuationToken=", StringComparison.Ordinal);
        await Assert.That(queries[1]).Contains("continuationToken=next%2Bpage%26check", StringComparison.Ordinal);
    }

    /// <summary>
    /// Distinguishes a truncated search from a complete result on the last allowed page.
    /// </summary>
    [Test]
    [Arguments(true, null)]
    [Arguments(false, WorkspaceProviderFailure.NotFound)]
    [Arguments(false, WorkspaceProviderFailure.Unavailable)]
    [EpicRequirement("designer-complete-hosted-reads")]
    public async Task AzureReposHead_BoundsDistinctContinuationTokens(bool exact, WorkspaceProviderFailure? failure)
    {
        // Arrange
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = AzureRepo();

        // Act
        int reads = 0;

        // Assert
        using var providers = new HostedTestServices(new CallbackHandler(async _ =>
        {
            int page = ++reads;
            await Assert.That(page).IsBetween(1, 8);
            return RefPage(HttpStatusCode.OK, page == 8 && exact,
                page < 8 || failure == WorkspaceProviderFailure.Unavailable ? $"page-{page}" : null);
        }), new ProviderCredentials(null, _ => null));
        HostedRepositoryReader reader = providers.Reader;

        if (failure is { } expected)
        {
            WorkspaceProviderException error = (await Assert.That(() =>
                reader.ReadHeadAsync(connection, repository, "refs/heads/main", Cancellation)).ThrowsExactly<WorkspaceProviderException>())!;
            await Assert.That(error.Failure).IsEqualTo(expected);
        }
        else
        {
            await Assert.That(await reader.ReadHeadAsync(connection, repository, "refs/heads/main", Cancellation)).IsEqualTo("0123456789abcdef0123456789abcdef01234567");
        }

        await Assert.That(reads).IsEqualTo(8);
    }

    /// <summary>
    /// Preserves the caller's cancellation during a continuation request.
    /// </summary>
    [Test]
    [EpicRequirement("designer-complete-hosted-reads")]
    public async Task AzureReposHead_CancellationDuringContinuationPropagates()
    {
        // Arrange
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = AzureRepo();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        int requests = 0;
        using var providers = new HostedTestServices(new CallbackHandler(_ =>
        {
            if (++requests == 2)
            {
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            }

            return RefPage(HttpStatusCode.OK, false, "next");
        }), new ProviderCredentials(null, _ => null));
        HostedRepositoryReader reader = providers.Reader;

        // Act
        Func<Task> act = () =>
            reader.ReadHeadAsync(connection, repository, "refs/heads/main", stop.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(requests).IsEqualTo(2);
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
    [Test]
    [EpicRequirement("designer-scoped-credentials")]
    public async Task AzureDevOpsCredential_RequiresTheApprovedWorkspaceAndEndpoint()
    {
        // Arrange
        var workspace = Guid.NewGuid();
        var scopes = new ProviderCredentials($"{workspace:D}=https://dev.azure.com/approved", name =>
            name == "EPIC_ADO_PAT" ? "synthetic-token" : null);
        var seen = new List<(string Path, string? Scheme)>();
        using var reader = new GitSourceOverProviders(new CallbackHandler(request =>
        {
            seen.Add((request.RequestUri!.AbsolutePath, request.Headers.Authorization?.Scheme));
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }), scopes);

        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, "AzureDevOps", new("https://dev.azure.com/approved"));

        // Act
        WorkspaceProviderConnection[] candidates =
        [
            connection,
            connection with { ServiceUrl = new Uri("https://dev.azure.com/other") },
            connection with { WorkspaceId = Guid.NewGuid() }
        ];

        // Assert
        foreach (WorkspaceProviderConnection candidate in candidates)
        {
            await Assert.That(() => reader.ResolveAsync(candidate, "Project/Repo", Cancellation)).ThrowsExactly<DesignerNotFoundException>();
        }

        await Assert.That(seen.Select(item => item.Scheme)).IsEquivalentTo(new[] { "Basic", null, null }, CollectionOrdering.Matching);
        await Assert.That(seen[0].Path).StartsWith("/approved/", StringComparison.Ordinal);
        await Assert.That(seen[1].Path).StartsWith("/other/", StringComparison.Ordinal);
    }

    /// <summary>
    /// Reports a refused credential as an outage and keeps an anonymous refusal hidden.
    /// </summary>
    [Test]
    [Arguments("GitHub", "https://github.com", "EPIC_GITHUB_TOKEN", "owner/repository", HttpStatusCode.Unauthorized, "Bearer")]
    [Arguments("AzureDevOps", "https://dev.azure.com/approved", "EPIC_ADO_PAT", "Project/Repo", HttpStatusCode.Unauthorized, "Basic")]
    [Arguments("GitHub", "https://github.com", "EPIC_GITHUB_TOKEN", "owner/repository", HttpStatusCode.Forbidden, "Bearer")]
    [Arguments("AzureDevOps", "https://dev.azure.com/approved", "EPIC_ADO_PAT", "Project/Repo", HttpStatusCode.Forbidden, "Basic")]
    [EpicRequirement("designer-scoped-credentials")]
    public async Task RefusedCredential_ReportsTheSourceUnavailable(string provider, string endpoint, string variable, string locator,
        HttpStatusCode refusal, string scheme)
    {
        // Arrange
        var workspace = Guid.NewGuid();
        var scopes = new ProviderCredentials($"{workspace:D}={endpoint}", name => name == variable ? "expired-token" : null);
        var schemes = new List<string?>();
        using var reader = new GitSourceOverProviders(new CallbackHandler(request =>
        {
            schemes.Add(request.Headers.Authorization?.Scheme);
            return new HttpResponseMessage(refusal);
        }), scopes);
        var approved = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, provider, new(endpoint));

        // Act
        Func<Task> act = () => reader.ResolveAsync(approved, locator, Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerSourceException>();
        await Assert.That(() =>
            reader.ResolveAsync(approved with { WorkspaceId = Guid.NewGuid() }, locator, Cancellation)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(schemes).IsEquivalentTo(new[] { scheme, null }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Names the variable and the entry when the operator's approval list cannot be read, without repeating its value.
    /// </summary>
    [Test]
    [Arguments("""[{"workspaceId":"workspace","serviceUrl":"https://github.com/"}]""", 1)]
    [Arguments("10000000-0000-0000-0000-000000000010", 1)]
    [Arguments("not-a-workspace=https://github.com", 1)]
    [Arguments("00000000-0000-0000-0000-000000000000=https://github.com", 1)]
    [Arguments("10000000-0000-0000-0000-000000000010=github.com", 1)]
    [Arguments("10000000-0000-0000-0000-000000000010=https://github.com/acme", 1)]
    [Arguments("10000000-0000-0000-0000-000000000010=https://github.com,10000000-0000-0000-0000-000000000010=https://example.com/secret", 2)]
    [EpicRequirement("designer-scoped-credentials")]
    public async Task MalformedScopes_NameTheVariableAndTheEntry(string configured, int entry)
    {
        // Arrange

        // Act
        Func<ProviderCredentials> act = () => new ProviderCredentials(configured, _ => null);

        // Assert
        InvalidOperationException failure = (await Assert.That(act).ThrowsExactly<ProviderCredentialScopeException>())!;

        await Assert.That(failure.Message).StartsWith($"EPIC_PROVIDER_CREDENTIAL_SCOPES entry {entry} is invalid.", StringComparison.Ordinal);
        await Assert.That(failure.Message).DoesNotContain("secret", StringComparison.Ordinal);
        await Assert.That(failure.Message).DoesNotContain("acme", StringComparison.Ordinal);
    }

    /// <summary>
    /// Admits only GitHub and an Azure DevOps Services organization, and never keeps the host the caller wrote.
    /// </summary>
    [Test]
    [Arguments("GitHub", "https://GitHub.com", "https://github.com/")]
    [Arguments("AzureDevOps", "https://dev.azure.com/Approved/", "https://dev.azure.com/approved/")]
    [Arguments("AzureDevOps", "https://approved.visualstudio.com", "https://dev.azure.com/approved/")]
    [Arguments("GitHub", "http://github.com", null)]
    [Arguments("GitHub", "https://github.com:8443", null)]
    [Arguments("GitHub", "https://token@github.com", null)]
    [Arguments("GitHub", "https://github.com/?next=1", null)]
    [Arguments("GitHub", "https://github.com/#fragment", null)]
    [Arguments("GitHub", "https://github.com/acme", null)]
    [Arguments("GitHub", "https://github.com.example.org", null)]
    [Arguments("GitHub", "https://dev.azure.com/approved", null)]
    [Arguments("AzureDevOps", "https://github.com", null)]
    [Arguments("AzureDevOps", "https://dev.azure.com", null)]
    [Arguments("AzureDevOps", "https://dev.azure.com/approved/project", null)]
    [Arguments("AzureDevOps", "https://approved.visualstudio.com/project", null)]
    [Arguments("AzureDevOps", "https://dev.azure.com//Approved//", "https://dev.azure.com/approved/")]
    [Arguments("AzureDevOps", "https://dev.azure.com/approved_team", null)]
    [Arguments("AzureDevOps", "https://dev.azure.com/approved%20team", null)]
    [Arguments("AzureDevOps", "https://approved.visualstudio.com//", null)]
    [Arguments("AzureDevOps", "https://approved.visualstudio.com.example.org", null)]
    [Arguments("AzureDevOps", "https://app.roved.visualstudio.com", null)]
    [Arguments("Bitbucket", "https://bitbucket.org", null)]
    [EpicRequirement("designer-scoped-credentials")]
    public async Task ProviderEndpoint_IsNormalizedToAKnownHostOrRejected(string provider, string address, string? normalized)
    {

        // Act
        // Arrange
        // Assert
        if (normalized is null)
        {
            await Assert.That(((await Assert.That(() =>
                Sut(provider, new Uri(address))).ThrowsExactly<WorkspaceProviderException>())!).Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
            return;
        }

        await Assert.That(Sut(provider, new Uri(address)).AbsoluteUri).IsEqualTo(normalized);
    }

    /// <summary>
    /// Gives a provider without a credential of its own public access only.
    /// </summary>
    [Test]
    [EpicRequirement("designer-scoped-credentials")]
    public async Task UnknownProvider_NeverReceivesAnotherProvidersCredential()
    {
        // Arrange
        var workspace = Guid.NewGuid();
        var scopes = new ProviderCredentials($"{workspace:D}=https://dev.azure.com/approved", _ => "synthetic-token");
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, "AzureDevOps", new("https://dev.azure.com/approved"));

        // Act
        ProviderCredential actual = scopes.ForConnection(connection);

        // Assert
        await Assert.That(actual.IsAnonymous).IsFalse();
        await Assert.That(scopes.ForConnection(connection with { Provider = "Bitbucket" }).IsAnonymous).IsTrue();
    }

    /// <summary>
    /// Proves that exact line endings and the last path change come from the requested commit through either provider.
    /// </summary>
    [Test]
    [Arguments(true, "\r\n", "\r\n")]
    [Arguments(false, "\n", "\n")]
    [Arguments(true, "\r", "\r\n")]
    [Arguments(false, "\r", "\r")]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task EvidenceTransport_UsesPinnedFileAndPathHistory(bool github, string firstEnding, string secondEnding)
    {
        // Arrange
        var workspace = Guid.NewGuid();
        var source = Guid.NewGuid();
        string provider = github ? "GitHub" : "AzureDevOps";
        var endpoint = new Uri(github ? "https://github.com" : "https://dev.azure.com/approved");
        string repositoryId = github ? "42" : "10000000-0000-0000-0000-000000000001";
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, provider, endpoint);
        string root = github ? $"/repositories/{repositoryId}" : $"/approved/_apis/git/repositories/{repositoryId}";
        var fileRoutes = new List<string>();
        byte[] contents = Encoding.UTF8.GetBytes($"  first{firstEnding}  second{secondEnding}third");
        using var reader = new GitSourceOverProviders(new CallbackHandler(request =>
            Respond(request, github, root, fileRoutes, contents)), new ProviderCredentials(null, _ => null));
        var resolved = new ResolvedHostedRepository(new(github ? "github" : "ado", endpoint.AbsoluteUri, repositoryId), "owner/pricing",
            "pricing", new("https://github.com/owner/pricing.git"));

        // Act
        var actual = await reader.ReadHeadAsync(connection, resolved, RefName, Cancellation);

        // Assert
        await Assert.That(actual).IsEqualTo(Head);
        var baseline = new GitSourceBaseline(source, RefName, Head, DateTimeOffset.UnixEpoch);
        CodeLocation[] evidence = await reader.ReadLocationsAsync(connection, resolved, baseline,
            [new(Path, 1, 2, "Explains pricing."), new(Path, 3, 3, "Finishes pricing.")], Cancellation);

        await Assert.That(evidence[0].Excerpt).IsEqualTo($"  first{firstEnding}  second{secondEnding}");
        await Assert.That(evidence[1].Excerpt).IsEqualTo("third");
        foreach (CodeLocation item in evidence)
        {
            await Assert.That(item.LastChangedCommit).IsEqualTo(LastChange);
            await Assert.That(item.GitRepositorySourceId).IsEqualTo(source);
        }
        await Assert.That(fileRoutes).HasSingleItem();
    }

    /// <summary>
    /// Rejects oversized provider responses and signals rate limiting as an availability failure.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.TooManyRequests)]
    [Arguments(HttpStatusCode.OK)]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task ProviderFailures_ReportUnavailableWithinTheReadBudget(HttpStatusCode status)
    {
        // Arrange
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        using var reader = new GitSourceOverProviders(new CallbackHandler(_ =>
            new HttpResponseMessage(status)
            {
                Content = new ByteArrayContent(new byte[HostedProviderHttp.ResponseLimit + 1])
            }), new ProviderCredentials(null, _ => null));

        // Act
        Func<Task> act = () => reader.ResolveAsync(connection, "owner/repository", Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerSourceException>();
    }

    /// <summary>
    /// Tells a rate limit and a redirect apart from content that an anonymous caller may not see.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.Forbidden, "X-RateLimit-Remaining", "0", true)]
    [Arguments(HttpStatusCode.Forbidden, "Retry-After", "60", true)]
    [Arguments(HttpStatusCode.Forbidden, "X-RateLimit-Remaining", "12", false)]
    [Arguments(HttpStatusCode.MovedPermanently, "Location", "https://api.github.com/repositories/42", true)]
    [Arguments(HttpStatusCode.InternalServerError, "X-Request-Id", "1", true)]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task AnonymousRefusal_IsHiddenUnlessTheProviderSignalsAnOutage(HttpStatusCode status, string header, string value, bool outage)
    {
        // Arrange
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        using var reader = new GitSourceOverProviders(new CallbackHandler(_ =>
        {
            var response = new HttpResponseMessage(status);
            response.Headers.TryAddWithoutValidation(header, value);
            return response;
        }), new ProviderCredentials(null, _ => null));

        // Act
        Task Resolve() => reader.ResolveAsync(connection, "owner/repository", Cancellation);

        // Assert
        if (outage)
        {
            await Assert.That(Resolve).ThrowsExactly<DesignerSourceException>();
        }
        else
        {
            await Assert.That(Resolve).ThrowsExactly<DesignerNotFoundException>();
        }
    }

    /// <summary>
    /// Reads the pinned commit and each directory once for all files of one inspection.
    /// </summary>
    [Test]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task GitHubInspection_ReadsTheSharedCommitAndTreesOnce()
    {
        // Arrange
        const string otherBlob = "6666666666666666666666666666666666666666";
        const string root = "/repositories/42";
        var routes = new List<string>();
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        var repository = new ResolvedHostedRepository(new("github", "https://github.com/owner", "42"), "owner/pricing", "pricing",
            new("https://github.com/owner/pricing.git"));
        using var reader = new GitSourceOverProviders(new CallbackHandler(async request =>
        {
            routes.Add(request.RequestUri!.AbsolutePath[root.Length..]);
            return await Respond(request, github: true, root, siblingBlob: otherBlob);
        }), new ProviderCredentials(null, _ => null));

        // Act
        CodeLocation[] evidence = await reader.ReadLocationsAsync(connection, repository,
            new(Guid.NewGuid(), RefName, Head, DateTimeOffset.UnixEpoch),
            [new(Path, 1, 1, "Prices."), new("src/Order.cs", 2, 2, "Orders."), new(Path, 3, 3, "Totals.")], Cancellation);

        // Assert
        await Assert.That(evidence.Select(item => item.Excerpt!)).IsEquivalentTo(["  first\r\n", "  second\r\n", "third"], CollectionOrdering.Matching);
        await Assert.That(routes.Where(route => route == $"/git/commits/{Head}")).HasSingleItem();
        await Assert.That(routes.Where(route => route == $"/git/trees/{RootTree}")).HasSingleItem();
        await Assert.That(routes.Where(route => route == $"/git/trees/{ChildTree}")).HasSingleItem();
        await Assert.That(routes.Where(route => route.StartsWith("/git/blobs/", StringComparison.Ordinal))).IsEquivalentTo([$"/git/blobs/{Blob}", $"/git/blobs/{otherBlob}"], CollectionOrdering.Matching);
        await Assert.That(routes.Count).IsEqualTo(7);
    }

    /// <summary>
    /// Stops an inspection whose excerpts together exceed the limit, although every file is within its own limit.
    /// </summary>
    [Test]
    [Arguments('x', 2047)]
    [Arguments('é', 1023)]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task Inspection_RejectsExcerptsBeyondTheTotalLimit(char character, int lineContentLength)
    {
        // Arrange
        string line = new string(character, lineContentLength) + "\n";
        byte[] contents = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(line, 600)));
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));
        var repository = new ResolvedHostedRepository(new("github", "https://github.com/owner", "42"), "owner/pricing", "pricing",
            new("https://github.com/owner/pricing.git"));
        using var reader = new GitSourceOverProviders(new CallbackHandler(request =>
            Respond(request, true, "/repositories/42", [], contents)), new ProviderCredentials(null, _ => null));
        var baseline = new GitSourceBaseline(Guid.NewGuid(), RefName, Head, DateTimeOffset.UnixEpoch);

        // Act
        CodeLocation[] actual = await reader.ReadLocationsAsync(connection, repository, baseline,
            [new(Path, 1, 500, "")], Cancellation);

        // Assert
        CodeLocation excerpt = await Assert.That(actual).HasSingleItem();
        await Assert.That(Encoding.UTF8.GetByteCount(excerpt.Excerpt!)).IsEqualTo(500 * Encoding.UTF8.GetByteCount(line));
        await Assert.That(() => reader.ReadLocationsAsync(connection, repository, baseline,
            [new(Path, 1, 500, ""), new(Path, 501, 520, "")], Cancellation)).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => reader.ReadLocationsAsync(connection, repository, baseline,
            [new(Path, 601, 601, "")], Cancellation)).ThrowsExactly<DesignerValidationException>();
    }

    /// <summary>
    /// Refuses archive entries that are ambiguous, not regular files, too large or not text.
    /// </summary>
    [Test]
    [EpicRequirement("designer-archive-evidence")]
    public async Task ArchiveEntry_MustBeOneBoundedRegularTextFile()
    {
        // Arrange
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

        // Act
        var actual = await source.ReadAsync("Src/Text.yaml", Cancellation);

        // Assert
        await Assert.That(actual).IsEqualTo("Visible: true");
        await Assert.That(await source.ReadAsync("Src/Regular.yaml", Cancellation)).IsEqualTo("Visible: true");
        foreach (string entry in new[] { "Src/Twice.yaml", "Src/Folder/", "Src/DosFolder.yaml", "Src/UnixFolder.yaml", "Src/Pipe.yaml", "Src/Link.yaml", "Src/Large.yaml", "Src/Binary.yaml", "Src/Latin.yaml", "Src/Missing.yaml" })
        {
            await Assert.That(() => source.ReadAsync(entry, Cancellation)).ThrowsExactly<DesignerValidationException>();
        }

        using var invalid = new GitEvidenceText("not an archive"u8.ToArray());
        await Assert.That(() => invalid.ReadAsync("Src/Text.yaml", Cancellation)).ThrowsExactly<DesignerValidationException>();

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
    [Test]
    [EpicRequirement("designer-hosted-evidence")]
    public async Task MalformedProviderMetadata_ReportsSourceUnavailable()
    {
        // Arrange

        // Act
        var github = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));

        // Assert
        using (var reader = new GitSourceOverProviders(new CallbackHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id":"42","name":"pricing","owner":{"login":"owner"}}""") }),
            new ProviderCredentials(null, _ => null)))
        {
            await Assert.That(() => reader.ResolveAsync(github, "owner/pricing", Cancellation)).ThrowsExactly<DesignerSourceException>();
        }

        using (var reader = new GitSourceOverProviders(new CallbackHandler(request =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri!.AbsolutePath == "/repos/owner/pricing"
                    ? """{"id":42,"name":"pricing","owner":{"login":"owner"}}"""
                    : "{}")
            }), new ProviderCredentials(null, _ => null)))
        {
            await Assert.That(() => reader.ResolveAsync(github, "owner/pricing", Cancellation)).ThrowsExactly<DesignerSourceException>();
        }

        var ado = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "AzureDevOps", new("https://dev.azure.com/approved"));
        var adoSource = new ResolvedHostedRepository(new("ado", ado.ServiceUrl.AbsoluteUri, "10000000-0000-0000-0000-000000000001"),
            "Sales/Pricing", "Pricing", new("https://dev.azure.com/approved/Sales/_git/Pricing"));
        using (var reader = new GitSourceOverProviders(new CallbackHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"value":{}}""") }),
            new ProviderCredentials(null, _ => null)))
        {
            await Assert.That(() => reader.ReadHeadAsync(ado, adoSource, RefName, Cancellation)).ThrowsExactly<DesignerSourceException>();
        }

        var gitHubSource = new ResolvedHostedRepository(new("github", "https://github.com/owner", "42"),
            "owner/pricing", "pricing", new("https://github.com/owner/pricing.git"));
        using var gitReader = new GitSourceOverProviders(new CallbackHandler(async request =>
            request.RequestUri!.AbsolutePath.EndsWith($"/git/trees/{RootTree}", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"tree":{}}""") }
                : await Respond(request, true, "/repositories/42", [])), new ProviderCredentials(null, _ => null));

        await Assert.That(() => gitReader.ReadLocationsAsync(github, gitHubSource,
            new(Guid.NewGuid(), RefName, Head, DateTimeOffset.UnixEpoch), [new(Path, 1, 1, "")], Cancellation)).ThrowsExactly<DesignerSourceException>();
    }

    /// <summary>
    /// Identifies the unavailable source and the reason a successful provider response was rejected.
    /// </summary>
    [Test]
    [Arguments("{", "The provider returned invalid metadata.")]
    [Arguments("""{"owner":{"login":"owner"},"name":"pricing"}""", "The provider returned incomplete repository metadata.")]
    [EpicRequirement("designer-hosted-evidence")]
    public async Task InvalidSourceMetadata_LogsOnlyTheSourceAndValidationReason(string payload, string reason)
    {
        // Arrange
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));

        // Act
        var source = new GitRepositorySource(Guid.NewGuid(), connection.WorkspaceId, connection.Id, "github",
            "https://github.com/owner", "42", "owner/pricing", "pricing");

        // Assert
        using var reader = new GitSourceOverProviders(new CallbackHandler(async request =>
        {
            await Assert.That(request.RequestUri!.AbsolutePath).IsEqualTo("/repositories/42");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) };
        }), new ProviderCredentials(null, _ => null));
        var diagnostics = new MetadataDiagnostics();
        var access = new HostedSourceAccess(new SingleConnection(connection), reader.Source, diagnostics);

        VisibleSources visible = await access.VisibleAsync([source], Cancellation);

        await Assert.That(visible.Sources).IsEmpty();
        await Assert.That(visible.EvidenceUnavailable).IsTrue();
        await Assert.That(diagnostics.Rejections.Single()).IsEqualTo((source.Id, source.Provider, reason));
    }

    /// <summary>
    /// Keeps the other sources of a workspace visible when the stored repository ID of one source is malformed, and
    /// reports that evidence is unavailable.
    /// </summary>
    [Test]
    [Arguments("GitHub", "042")]
    [Arguments("GitHub", "42\n")]
    [Arguments("GitHub", "abc")]
    [Arguments("AzureDevOps", "10000000-0000-0000-0000-00000000000A")]
    [Arguments("AzureDevOps", " 10000000-0000-0000-0000-00000000000a")]
    [Arguments("AzureDevOps", "42")]
    [EpicRequirement("designer-hosted-evidence")]
    public async Task SourceWithAMalformedStoredId_LeavesTheOtherSourcesVisible(string provider, string malformedId)
    {
        // Arrange
        bool github = provider == "GitHub";
        var connection = new WorkspaceProviderConnection(Guid.Parse("30000000-0000-0000-0000-000000000003"),
            Guid.Parse("20000000-0000-0000-0000-000000000002"), provider, new(github ? "https://github.com" : "https://dev.azure.com/approved"));
        var good = new GitRepositorySource(Guid.Parse("50000000-0000-0000-0000-000000000005"), connection.WorkspaceId, connection.Id,
            github ? "github" : "ado", github ? "https://github.com/owner" : "https://dev.azure.com/approved",
            github ? "42" : "10000000-0000-0000-0000-00000000000a", github ? "owner/pricing" : "Sales/pricing", "pricing");
        GitRepositorySource malformed = good with { Id = Guid.Parse("60000000-0000-0000-0000-000000000006"), NativeRepositoryId = malformedId };
        using var reader = new GitSourceOverProviders(new CallbackHandler(request =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri!.AbsolutePath switch
                {
                    "/repositories/42" => """{"id":42,"name":"pricing","owner":{"login":"owner"}}""",
                    "/repositories/42/branches" => "[]",
                    "/approved/_apis/git/repositories/10000000-0000-0000-0000-00000000000a" =>
                        """{"id":"10000000-0000-0000-0000-00000000000a","name":"pricing","project":{"name":"Sales"}}""",
                    "/approved/_apis/git/repositories/10000000-0000-0000-0000-00000000000a/refs" => """{"value":[]}""",
                    _ => throw new InvalidOperationException("Unexpected provider route.")
                })
            }), new ProviderCredentials(null, _ => null));
        var access = new HostedSourceAccess(new SingleConnection(connection), reader.Source);

        // Act
        VisibleSources visible = await access.VisibleAsync([malformed, good], Cancellation);

        // Assert
        await Assert.That(visible.Sources.Keys).IsEquivalentTo(new[] { good.Id }, CollectionOrdering.Matching);
        await Assert.That(visible.EvidenceUnavailable).IsTrue();
    }

    /// <summary>
    /// Reads pinned YAML from an archive and retains the tracked file's last change.
    /// </summary>
    [Test]
    [EpicRequirement("designer-archive-evidence")]
    public async Task EvidenceTransport_UsesTheExactArchiveEntryAndThePackageHistory()
    {
        // Arrange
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
        using var reader = new GitSourceOverProviders(new CallbackHandler(request =>
            Respond(request, false, $"/approved/_apis/git/repositories/{repository}", files, package)),
            new ProviderCredentials(null, _ => null));

        // Act
        CodeLocation[] result = await reader.ReadLocationsAsync(connection, source, baseline,
            [new(Path, 1, 1, "", entry), new(Path, 1, 1, "", other), new(Path, 2, 2, "", entry)], Cancellation);

        // Assert
        await Assert.That(result.Select(location => location.Excerpt!)).IsEquivalentTo(["ValidationState: =IsMatch(IBAN)\r", "Visible: =true", "Visible: =ValidationState.None\r\n"], CollectionOrdering.Matching);
        await Assert.That(result.Select(location => location.ArchiveEntryPath!)).IsEquivalentTo([entry, other, entry], CollectionOrdering.Matching);
        foreach (CodeLocation location in result)
        {
            await Assert.That(location.LastChangedCommit).IsEqualTo(LastChange);
            await Assert.That(location.RelativePath).IsEqualTo(Path);
        }
        await Assert.That(files).HasSingleItem();
        await Assert.That(() => reader.ReadLocationsAsync(connection, source, baseline,
            [new(Path, 1, 1, "", "src/SignQuote.pa.yaml")], Cancellation)).ThrowsExactly<DesignerValidationException>();
    }

    private static async Task<HttpResponseMessage> Respond(HttpRequestMessage request, bool github, string root, List<string>? files = null,
        byte[]? bytes = null, string? siblingBlob = null)
    {
        Uri url = request.RequestUri!;
        await Assert.That(url.AbsolutePath).StartsWith(root, StringComparison.Ordinal);
        string path = url.AbsolutePath[root.Length..];
        string query = Uri.UnescapeDataString(url.Query);
        if (path == $"/git/blobs/{Blob}" || path == $"/blobs/{Blob}"
            || github && siblingBlob is not null && path == $"/git/blobs/{siblingBlob}")
        {
            files?.Add(path);
            await Assert.That((request.Headers.Accept.Single()).MediaType).IsEqualTo(github ? "application/vnd.github.raw+json" : "application/octet-stream");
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
    [Test]
    [EpicRequirement("designer-scoped-work-item-provider")]
    public async Task AzureBoards_ResolvesCanonicalIdTitleAndUrlWithinTheApprovedConnection()
    {
        // Arrange
        var workspace = Guid.NewGuid();
        var scopes = new ProviderCredentials($"{workspace:D}=https://dev.azure.com/approved", _ => "synthetic-token");

        // Act
        int requests = 0;

        // Assert
        using var providers = new HostedTestServices(new CallbackHandler(async request =>
        {
            requests++;
            await Assert.That(request.Headers.Authorization?.Scheme).IsEqualTo("Basic");
            await Assert.That(request.RequestUri!.AbsolutePath).IsEqualTo("/approved/_apis/wit/workitems/42");
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":42,"fields":{"System.Title":"Confirm quote","System.TeamProject":"Sales Team"}}""",
                    Encoding.UTF8, "application/json")
            };
        }), scopes);
        HostedProviderHttp http = providers.AdoHttp;
        var provider = new AdoWorkItemProvider(http);
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, "AzureDevOps", new("https://dev.azure.com/approved"));

        await Assert.That(() =>
            provider.ResolveAsync(connection, "https://dev.azure.com/foreign/Sales/_workitems/edit/42", Cancellation)).ThrowsExactly<WorkspaceProviderException>();
        await Assert.That(() =>
            provider.ResolveAsync(connection, "https://dev.azure.com@foreign.example/Sales/_workitems/edit/42", Cancellation)).ThrowsExactly<WorkspaceProviderException>();
        await Assert.That(requests).IsEqualTo(0);

        WorkspaceWorkItem byNumber = await provider.ResolveAsync(connection, "42", Cancellation);
        WorkspaceWorkItem byUrl = await provider.ResolveAsync(connection, "https://approved.visualstudio.com/Sales/_workitems/edit/0042", Cancellation);
        await Assert.That(byUrl).IsEqualTo(byNumber);
        await Assert.That(byUrl.ExternalId).IsEqualTo("42");
        await Assert.That(byUrl.Organization).IsEqualTo("approved");
        await Assert.That(byUrl.Title).IsEqualTo("Confirm quote");
        await Assert.That(byUrl.Url.AbsoluteUri).IsEqualTo("https://dev.azure.com/approved/Sales%20Team/_workitems/edit/42");
        await Assert.That(requests).IsEqualTo(2);
    }

    /// <summary>
    /// The production composition: Designer's evidence capture over the Workspace provider reader.
    /// </summary>
    private sealed class GitSourceOverProviders(HttpMessageHandler handler, ProviderCredentials scopes) : IDisposable
    {
        private readonly HostedTestServices _providers = new(handler, scopes);

        public HostedGitSource Source => new(_providers.Reader);

        public Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken) =>
            Source.ResolveAsync(connection, locator, cancellationToken);

        public Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName,
            CancellationToken cancellationToken) => Source.ReadHeadAsync(connection, repository, refName, cancellationToken);

        public Task<CodeLocation[]> ReadLocationsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository,
            GitSourceBaseline baseline, CodeLocationInput[] locations, CancellationToken cancellationToken) =>
            Source.ReadLocationsAsync(connection, repository, baseline, locations, cancellationToken);

        public void Dispose() => _providers.Dispose();
    }

    private sealed class SingleConnection(WorkspaceProviderConnection connection) : IWorkspaceProviderConnectionReader
    {
        public WorkspaceProviderConnection? Find(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken) =>
            connection.WorkspaceId == workspaceId && connection.Id == connectionId ? connection : null;

    }

    private sealed class MetadataDiagnostics : IDesignerDiagnostics
    {
        public ConcurrentQueue<(Guid SourceId, string Provider, string Reason)> Rejections { get; } = new();

        public void ProviderBudgetExpired(string check, int completed, int requested) { }

        public void ProviderMetadataRejected(Guid sourceId, string provider, string reason) =>
            Rejections.Enqueue((sourceId, provider, reason));
    }

    internal sealed class CallbackHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        internal CallbackHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
            : this(request => Task.FromResult(respond(request))) { }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request);
    }
}

/// <summary>
/// Verifies the credential and write policy at the Workspace and Reviews composition boundaries.
/// </summary>
[Property("Requirement", "provider-access-ownership")]
public sealed class ProviderCompositionTests
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ReviewsIssueWrites_IgnoreHostWideHttpClientRetryDefaults()
    {
        int posts = 0;
        using var endpoint = new DesignerProviderTests.CallbackHandler(request =>
        {
            if (request.Method == HttpMethod.Get && request.RequestUri?.AbsolutePath == "/repos/team/repo")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        {"id":123,"owner":{"login":"team"},"private":true,"visibility":"private","has_issues":true,
                         "archived":false,"html_url":"https://github.com/team/repo"}
                        """)
                };
            }

            if (request.Method != HttpMethod.Post || request.RequestUri?.AbsolutePath != "/repos/team/repo/issues")
            {
                throw new InvalidOperationException("The scripted endpoint expected a GitHub issue write.");
            }
            posts++;
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });
        var services = new ServiceCollection();
        services.ConfigureHttpClientDefaults(builder => builder.AddStandardResilienceHandler());
        services.AddSingleton<IProviderCredentials>(new ProviderCredentials(null, _ => "synthetic-token"));
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(services);
        services.UseScriptedProvider(ProviderEndpoint.GitHub, () => endpoint);
        using ServiceProvider provider = services.BuildServiceProvider();
        IRepositoryIssueService issue = provider.GetServices<IssueProviderRegistration>().Single().Issues;

        PullRequestAccessException failure = (await Assert.That(() => issue.CreateAsync("https://github.com/team/repo",
            new ProviderRepositoryDto("github", "https://github.com/team", "123"), RepositoryVisibility.Private,
            new IssueDraftDto("Fixture issue", "Scripted write."), Cancellation)).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(posts).IsEqualTo(1);
        await Assert.That(failure.WriteMayHaveCompleted).IsTrue();
    }

    [Test]
    [Arguments("synthetic-token", true)]
    [Arguments(null, false)]
    [Arguments("invalid\npat", false)]
    public async Task WorkspaceSettings_UsesTheActualAzureDevOpsCredentialPolicy(string? token, bool configured)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IProviderCredentials>(new ProviderCredentials(null, _ => token));
        services.AddSingleton<IAdoSettingsService>(new DesignerProviderTests.WorkItemSettings(new Uri("https://dev.azure.com/northwind")));
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(services);
        using ServiceProvider provider = services.BuildServiceProvider();
        IConfigurationOwner page = provider.GetServices<IConfigurationOwner>().Single(owner => owner is AdoSettingsPageService);

        System.Text.Json.JsonElement values = await page.GetValuesAsync(Cancellation);

        await Assert.That(values.GetProperty("azureDevOpsPatConfigured").GetBoolean()).IsEqualTo(configured);
        await Assert.That(values.GetRawText()).DoesNotContain("synthetic-token", StringComparison.Ordinal);
    }

    [Test]
    public async Task CredentialStartup_LogsOnlyRecoveryTextOwnedByTheApprovalParser()
    {
        const string sentinel = "custom-credential-initialization-sentinel";
        var log = new DesignerProviderTests.CapturedProviderLog();
        var services = new ServiceCollection();
        services.AddSingleton<IProviderCredentials>(_ => throw new InvalidOperationException(sentinel));
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(services);
        using ServiceProvider provider = services.BuildServiceProvider();

        await Assert.That(() => WorkspaceProviders.VerifyCredentialScopes(provider, log)).ThrowsExactly<InvalidOperationException>();
        await Assert.That(log.Messages).IsEmpty();
    }

    [Test]
    [Property("Requirement", "provider-replay-and-deadlines")]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    [Arguments(HttpStatusCode.TooManyRequests)]
    public async Task HostedRead_ThatSucceedsWhenSentAgain_LogsNoFailure(HttpStatusCode refusal)
    {
        var log = new DesignerProviderTests.CapturedProviderLog();
        var reads = new RepositoryReads(refusal, refusals: 1);
        using var endpoint = new DesignerProviderTests.CallbackHandler(reads.Respond);
        using ServiceProvider provider = HostedReads(reads.Workspace, endpoint, log);

        ResolvedHostedRepository resolved = await provider.GetRequiredService<IWorkspaceHostedRepositories>()
            .ResolveAsync(reads.Connection, "owner/repository", Cancellation);

        await Assert.That(resolved).IsNotNull();
        await Assert.That(reads.Attempts).IsEqualTo(2);
        await Assert.That(ProviderReadEntries(log)).IsEmpty();
    }

    [Test]
    [Property("Requirement", "provider-replay-and-deadlines")]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    [Arguments(HttpStatusCode.TooManyRequests)]
    public async Task HostedRead_ThatKeepsFailing_LogsOneEntryForAllItsAttempts(HttpStatusCode refusal)
    {
        var log = new DesignerProviderTests.CapturedProviderLog();
        var reads = new RepositoryReads(refusal, refusals: int.MaxValue);
        using var endpoint = new DesignerProviderTests.CallbackHandler(reads.Respond);
        using ServiceProvider provider = HostedReads(reads.Workspace, endpoint, log);

        WorkspaceProviderException failure = (await Assert.That(() => provider.GetRequiredService<IWorkspaceHostedRepositories>()
            .ResolveAsync(reads.Connection, "owner/repository", Cancellation)).ThrowsExactly<WorkspaceProviderException>())!;

        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(reads.Attempts).IsEqualTo(3);
        string entry = (await Assert.That(ProviderReadEntries(log)).HasSingleItem())!;
        await Assert.That(entry).Contains($"answered {(int)refusal}", StringComparison.Ordinal);
    }

    [Test]
    [Property("Requirement", "provider-replay-and-deadlines")]
    public async Task HostedRead_WithoutAnAnswer_LogsWhatStoppedItAndNoProviderText()
    {
        const string sentinel = "provider-network-sentinel";
        var log = new DesignerProviderTests.CapturedProviderLog();
        var workspace = Guid.NewGuid();
        using var endpoint = new DesignerProviderTests.CallbackHandler((HttpRequestMessage _) => Task.FromException<HttpResponseMessage>(
            new HttpRequestException(sentinel, null, HttpStatusCode.ProxyAuthenticationRequired)));
        using ServiceProvider provider = HostedReads(workspace, endpoint, log);
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, "GitHub", new("https://github.com"));

        WorkspaceProviderException failure = (await Assert.That(() => provider.GetRequiredService<IWorkspaceHostedRepositories>()
            .ResolveAsync(connection, "owner/repository", Cancellation)).ThrowsExactly<WorkspaceProviderException>())!;

        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        string entry = (await Assert.That(ProviderReadEntries(log)).HasSingleItem())!;
        await Assert.That(entry).EndsWith("did not complete: Proxy.", StringComparison.Ordinal);
        await Assert.That(string.Join("\n", log.Messages)).DoesNotContain(sentinel, StringComparison.Ordinal);
        await Assert.That(failure.ToString()).DoesNotContain(sentinel, StringComparison.Ordinal);
    }

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task HostedRead_WithAnApprovedTokenThatCannotBeSent_IsRefusedBeforeSending()
    {
        var log = new DesignerProviderTests.CapturedProviderLog();
        var workspace = Guid.NewGuid();
        int sends = 0;
        using var endpoint = new DesignerProviderTests.CallbackHandler(_ =>
        {
            Interlocked.Increment(ref sends);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using ServiceProvider provider = HostedReads(workspace, endpoint, log, token: "invalid\ntoken");
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, "GitHub", new("https://github.com"));

        WorkspaceProviderException failure = (await Assert.That(() => provider.GetRequiredService<IWorkspaceHostedRepositories>()
            .ResolveAsync(connection, "owner/repository", Cancellation)).ThrowsExactly<WorkspaceProviderException>())!;

        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).IsEqualTo("The approved provider credential is invalid.");
        await Assert.That(Volatile.Read(ref sends)).IsEqualTo(0);
        await Assert.That(ProviderReadEntries(log)).IsEmpty();
    }

    private static ServiceProvider HostedReads(Guid workspace, HttpMessageHandler endpoint, DesignerProviderTests.CapturedProviderLog log,
        string token = "synthetic-token")
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(log));
        services.AddSingleton<IProviderCredentials>(new ProviderCredentials($"{workspace:D}=https://github.com", _ => token));
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(services);
        services.UseScriptedProvider(ProviderEndpoint.GitHub, () => endpoint);
        return services.BuildServiceProvider();
    }

    private static IEnumerable<string> ProviderReadEntries(DesignerProviderTests.CapturedProviderLog log) =>
        log.Messages.Where(message => message.StartsWith("Provider read of", StringComparison.Ordinal));

    /// <summary>
    /// Refuses the repository read a number of times before it answers, and lets the pipeline resend at once.
    /// </summary>
    private sealed class RepositoryReads(HttpStatusCode refusal, int refusals)
    {
        private int _attempts;

        internal Guid Workspace { get; } = Guid.NewGuid();

        internal WorkspaceProviderConnection Connection => new(Guid.NewGuid(), Workspace, "GitHub", new("https://github.com"));

        internal int Attempts => Volatile.Read(ref _attempts);

        internal HttpResponseMessage Respond(HttpRequestMessage request)
        {
            if (request.RequestUri!.AbsolutePath != "/repos/owner/repository")
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") };
            }

            if (Interlocked.Increment(ref _attempts) <= refusals)
            {
                // A wait of zero seconds is honoured as it stands, so no test waits for a backoff.
                var refused = new HttpResponseMessage(refusal) { Content = new StringContent("{}") };
                refused.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
                return refused;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"id":42,"name":"repository","owner":{"login":"owner"},"private":true,"visibility":"private",
                     "has_issues":true,"archived":false,"html_url":"https://github.com/owner/repository"}
                    """)
            };
        }
    }

}
