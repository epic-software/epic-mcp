using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Reviews;
using Epic.Reviews.Composition;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Reviews.Tests;

/// <summary>
/// Gives each case a migrated file and the production application graph.
/// </summary>
internal sealed class ReviewsScenario : IAsyncDisposable
{
    internal static Guid Workspace { get; } = Guid.Parse("f93a21a4-948c-4871-b3be-ed1deee00001");
    internal static Guid Repository { get; } = Guid.Parse("f93a21a4-948c-4871-b3be-ed1deee00002");
    internal static Guid ForeignWorkspace { get; } = Guid.Parse("f93a21a4-948c-4871-b3be-ed1deee00003");
    private readonly string _directory;
    private readonly Action<IServiceCollection, string>? _customize;
    private readonly IWorkspaceRepositoryAssignments? _assignments;
    private ServiceProvider _provider = null!;
    private readonly CancellationTokenSource _budget = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current!.Execution.CancellationToken);

    private ReviewsScenario(string directory, Action<IServiceCollection, string>? customize, IWorkspaceRepositoryAssignments? assignments)
    {
        _directory = directory;
        _customize = customize;
        _assignments = assignments;
        DatabasePath = Path.Combine(directory, "reviews.db");
    }

    internal string DatabasePath { get; }
    internal ScenarioClock Clock { get; } = new();
    internal ScenarioCatalog Catalog { get; } = new();
    internal ForbiddenReviewProviders Outbound { get; } = new();
    internal CancellationToken Token => _budget.Token;
    internal static DateTimeOffset RaisedAt { get; } = new(2026, 2, 3, 4, 5, 6, TimeSpan.Zero);
    internal static DateTimeOffset DecidedAt { get; } = new(2026, 2, 3, 5, 17, 29, TimeSpan.Zero);

    /// <summary>
    /// Creates a separately migrated file and production Reviews core so a case owns all database and service lifetime.
    /// </summary>
    /// <param name="customize">Optional registration override, applied after the shared core; receives the prepared absolute file path.</param>
    /// <param name="timeout">Overrides the one-minute operation deadline that starts after setup.</param>
    /// <param name="arrangeDatabase">Optionally supplies a historical database in the owned fixture directory before preparation.</param>
    /// <param name="assignments">An optional assignment reader registered before the shared core applies host scope.</param>
    /// <param name="startBudget">An optional scheduler for observing the operation deadline without wall-clock timing.</param>
    /// <param name="seedCatalog">Sets up the fixture's normal workspace and repository unless the case registers its own.</param>
    /// <param name="durableOwner">Overrides the repository's persisted workspace owner independently of the assignment reader.</param>
    /// <returns>A scenario the caller must asynchronously dispose after its operations finish.</returns>
    /// <remarks>Persistence setup has its own two-minute cancellation budget. Catalog facts, clock and forbidden outbound ports stay local to this instance; no host or provider client is started.</remarks>
    internal static async Task<ReviewsScenario> CreateAsync(Action<IServiceCollection, string>? customize = null, TimeSpan? timeout = null,
        Func<string, CancellationToken, Task>? arrangeDatabase = null, IWorkspaceRepositoryAssignments? assignments = null,
        Action<CancellationTokenSource, TimeSpan>? startBudget = null, bool seedCatalog = true, Guid? durableOwner = null)
    {
        var directory = Path.Combine(Path.GetTempPath(), "Epic.Reviews.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        CancellationToken testToken = TestContext.Current!.Execution.CancellationToken;
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(testToken);
        setup.CancelAfter(TimeSpan.FromMinutes(2));
        var scenario = new ReviewsScenario(directory, customize, assignments);
        string phase = "arranging the Reviews database";
        try
        {
            if (arrangeDatabase is not null)
            {
                await arrangeDatabase(scenario.DatabasePath, setup.Token);
                phase = "migrating the Reviews database";
                await EpicDatabaseMigrator.ApplyAsync(scenario.DatabasePath, setup.Token);
            }
            else
            {
                phase = "copying the Reviews database";
                await TestDatabase.CreateAsync(scenario.DatabasePath, setup.Token);
            }
            if (seedCatalog)
            {
                phase = "seeding durable repository ownership";
                await CatalogSeed.EnsureRepositoryAsync(scenario.DatabasePath, Repository, workspace: durableOwner ?? Workspace,
                    organizationId: scenario.Catalog.FindWorkspace(Workspace, setup.Token)!.OrganizationId, cancellationToken: setup.Token);
            }
            phase = "composing Reviews services";
            scenario._provider = scenario.Compose();
            setup.Token.ThrowIfCancellationRequested();
            TimeSpan budget = timeout ?? TimeSpan.FromMinutes(1);
            if (startBudget is null)
            {
                scenario._budget.CancelAfter(budget);
            }
            else
            {
                startBudget(scenario._budget, budget);
            }
            return scenario;
        }
        catch (Exception error)
        {
            await scenario.DisposeAsync();
            if (error is OperationCanceledException && setup.IsCancellationRequested && !testToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Reviews fixture timed out after two minutes while {phase}.", error);
            }

            throw;
        }
    }

    private ServiceProvider Compose()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IWorkspaceCatalogQueryService>(Catalog);
        services.AddSingleton<IGitOriginQueryService>(Outbound);
        services.AddSingleton<IPullRequestQueryService>(Outbound);
        services.AddSingleton<IPullRequestCommentService>(Outbound);
        services.AddSingleton<IRepositoryIssueService>(Outbound);
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<IWorkspaceHostedCommitVerifier>(LocalOnlyHostedCommitVerifier.Instance);
        if (_assignments is not null)
        {
            services.AddSingleton(_assignments);
        }

        services.AddReviewsCore(DatabasePath);
        _customize?.Invoke(services, DatabasePath);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    /// <summary>
    /// Runs an application-port call in its own scope while keeping assertions in the test method.
    /// </summary>
    /// <typeparam name="TService">The service registered by production composition or an explicit scenario override.</typeparam>
    /// <typeparam name="T">The callback result; callers own disposal when the result is itself a resource.</typeparam>
    /// <param name="action">A non-null callback receiving the resolved service and scenario token. Forward or link that token for asynchronous work.</param>
    /// <returns>The callback result after the operation scope has been disposed.</returns>
    /// <remarks>A new scope does not imply a new singleton service instance. Adapters retain their own operation-context lifetime.</remarks>
    internal async Task<T> ExecuteAsync<TService, T>(Func<TService, CancellationToken, Task<T>> action) where TService : notnull
    {
        await using AsyncServiceScope scope = _provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>(), Token);
    }

    /// <summary>
    /// Recreates the service root against the retained file so replay checks cannot rely on prior service instances.
    /// </summary>
    /// <remarks>Finish active operations before restarting. The clock, controlled catalog, forbidden-call counter and database remain; migrations are not reapplied.</remarks>
    internal async Task RestartAsync()
    {
        await _provider.DisposeAsync();
        _provider = Compose();
    }

    /// <summary>
    /// Arranges the shared queue concern with independently supplied raising and evidence attribution.
    /// </summary>
    /// <param name="id">The stable caller-owned Flag identity used by the case.</param>
    /// <param name="evidence">Optional package; null selects the fixture's default Evidence author rather than an absent reporter.</param>
    /// <returns>The real registration receipt after storage returns.</returns>
    /// <remarks>The clock temporarily selects the fixed raising instant, then restores the decision instant on success or failure. Use this arrangement serially, before concurrent decision operations.</remarks>
    internal async Task<RegisteredFlag> RaiseAsync(string id, EvidencePayload? evidence = null)
    {
        Clock.Now = RaisedAt;
        try
        {
            return await ExecuteAsync<IFlagRegistrationService, RegisteredFlag>((storage, token) =>
                storage.RegisterAsync(new(id, Workspace, Repository, "Queue drops a request", "The accepted request is lost.",
                    "Flag raiser", ReviewTestData.Source.Commit, evidence ?? new(new("Evidence author", "EA", "author-subject")), Branch: ReviewTestData.Source.Branch), token));
        }
        finally { Clock.Now = DecidedAt; }
    }

    internal Task<FlagDecisionReceipt> DecideAsync(string id, FlagVerdict verdict, string actor = "Decision reviewer", Guid? workspace = null,
        string? expectedRevisionId = null) =>
        ExecuteAsync<IFlagDecisionService, FlagDecisionReceipt>((service, token) =>
            service.DecideAsync(new(workspace ?? Workspace, id, expectedRevisionId ?? "flag-" + id, verdict, actor), token));

    internal Task<ReviewSnapshot> SnapshotAsync(Guid? workspace = null, int size = 50, long? findingCursor = null, long? flagCursor = null) =>
        ExecuteAsync<IReviewQueryService, ReviewSnapshot>((query, token) =>
            query.ReadAsync(new(workspace ?? Workspace, size, findingCursor, flagCursor), token));

    internal Task<FlagDetail?> FlagAsync(string id, Guid? workspace = null) =>
        ExecuteAsync<IReviewQueryService, FlagDetail?>((query, token) => query.FindFlagAsync(workspace ?? Workspace, id, token));

    internal Task<Contracts.FindingDetail?> FindingAsync(string id, Guid? workspace = null) =>
        ExecuteAsync<IReviewQueryService, Contracts.FindingDetail?>((query, token) => query.FindFindingAsync(workspace ?? Workspace, id, token));

    internal ReviewsDbContext OpenContext() => ReviewsDbContext.Create(DatabasePath);

    /// <summary>
    /// Ends the scenario budget and service lifetime, then exposes forbidden traffic or leaked database handles as test failures.
    /// </summary>
    /// <remarks>Await in-flight work before disposal. The forbidden-call assertion survives provider recreation; cleanup deletes only the resolved directory below the owned temporary root.</remarks>
    public async ValueTask DisposeAsync()
    {
        await _budget.CancelAsync();
        try
        {
            if (_provider is not null)
            {
                await _provider.DisposeAsync();
            }

            await Assert.That(Outbound.Calls).IsEqualTo(0);
        }
        finally
        {
            _budget.Dispose();
            string allowed = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Epic.Reviews.Tests")) + Path.DirectorySeparatorChar;
            string target = Path.GetFullPath(_directory);
            if (!target.StartsWith(allowed, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Scenario cleanup escaped its owned temporary directory.");
            }

            if (Directory.Exists(target))
            {
                // Setup and runtime use separate pools. Clearing them by file avoids disrupting parallel cases.
                using var setupConnection = new SqliteConnection(EpicDatabase.ConnectionString(DatabasePath));
                using var runtimeConnection = new SqliteConnection(EpicDatabase.ConnectionString(DatabasePath, SqliteOpenMode.ReadWrite));
                SqliteConnection.ClearPool(setupConnection);
                SqliteConnection.ClearPool(runtimeConnection);
                Directory.Delete(target, recursive: true);
            }
        }
    }
}

/// <summary>
/// Holds decision time stable across retries and root-provider recreation.
/// </summary>
internal sealed class ScenarioClock : TimeProvider
{
    internal DateTimeOffset Now { get; set; } = ReviewsScenario.DecidedAt;
    public override DateTimeOffset GetUtcNow() => Now;
}
