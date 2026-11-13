using Epic.Database.Migrations;
using Epic.Reviews.Composition;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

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
    private ServiceProvider _provider = null!;
    private readonly CancellationTokenSource _budget = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

    private ReviewsScenario(string directory, Action<IServiceCollection, string>? customize)
    {
        _budget.CancelAfter(TimeSpan.FromSeconds(30));
        _directory = directory;
        _customize = customize;
        DatabasePath = Path.Combine(directory, "reviews.db");
    }

    internal string DatabasePath { get; }
    internal ScenarioClock Clock { get; } = new();
    internal ScenarioCatalog Catalog { get; } = new();
    internal ForbiddenReviewProviders Outbound { get; } = new();
    internal CancellationToken Token => _budget.Token;
    internal static DateTimeOffset RaisedAt { get; } = new(2026, 2, 3, 4, 5, 6, TimeSpan.Zero);
    internal static DateTimeOffset DecidedAt { get; } = new(2026, 2, 3, 5, 17, 29, TimeSpan.Zero);

    internal static async Task<ReviewsScenario> CreateAsync(Action<IServiceCollection, string>? customize = null)
    {
        var directory = Path.Combine(Path.GetTempPath(), "Epic.Reviews.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var scenario = new ReviewsScenario(directory, customize);
        try
        {
            await EpicDatabaseMigrator.ApplyAsync(scenario.DatabasePath, scenario.Token);
            scenario._provider = scenario.Compose();
            return scenario;
        }
        catch
        {
            await scenario.DisposeAsync();
            throw;
        }
    }

    private ServiceProvider Compose()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IWorkspaceCatalogQueryService>(Catalog);
        services.AddSingleton<IGitOriginQueryService>(Outbound);
        services.AddSingleton<IPullRequestQueryService>(Outbound);
        services.AddSingleton<TimeProvider>(Clock);
        services.AddReviewsCore(DatabasePath);
        _customize?.Invoke(services, DatabasePath);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    internal async Task<T> ExecuteAsync<TService, T>(Func<TService, CancellationToken, Task<T>> action) where TService : notnull
    {
        await using var scope = _provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>(), Token);
    }

    internal async Task RestartAsync()
    {
        await _provider.DisposeAsync();
        _provider = Compose();
    }

    internal async Task<RegisteredFlag> RaiseAsync(string id, EvidencePayload? evidence = null)
    {
        Clock.Now = RaisedAt;
        try
        {
            return await ExecuteAsync<IFlagRegistrationStorageService, RegisteredFlag>((storage, token) =>
                storage.RegisterAsync(new(id, Workspace, Repository, "Queue drops a request", "The accepted request is lost.",
                    "Flag raiser", evidence ?? new(new("Evidence author", "EA", "author-subject"))), token).AsTask());
        }
        finally { Clock.Now = DecidedAt; }
    }

    internal Task<FlagDecisionReceipt> DecideAsync(string id, FlagVerdict verdict, string actor = "Decision reviewer", Guid? workspace = null) =>
        ExecuteAsync<IFlagDecisionService, FlagDecisionReceipt>((service, token) =>
            service.DecideAsync(new(workspace ?? Workspace, id, verdict, actor), token));

    internal Task<ReviewSnapshot> SnapshotAsync(Guid? workspace = null, int size = 50, long? findingCursor = null, long? flagCursor = null) =>
        ExecuteAsync<IReviewQueryService, ReviewSnapshot>((query, token) =>
            query.ReadAsync(new(workspace ?? Workspace, size, findingCursor, flagCursor), token));

    internal Task<FlagDetail?> FlagAsync(string id, Guid? workspace = null) =>
        ExecuteAsync<IReviewQueryService, FlagDetail?>((query, token) => query.FindFlagAsync(workspace ?? Workspace, id, token));

    internal Task<Contracts.FindingDetail?> FindingAsync(string id, Guid? workspace = null) =>
        ExecuteAsync<IReviewQueryService, Contracts.FindingDetail?>((query, token) => query.FindFindingAsync(workspace ?? Workspace, id, token));

    internal ReviewsDbContext OpenContext() => ReviewsDbContext.Create(DatabasePath);

    public async ValueTask DisposeAsync()
    {
        await _budget.CancelAsync();
        try
        {
            if (_provider is not null) await _provider.DisposeAsync();
            Assert.Equal(0, Outbound.Calls);
        }
        finally
        {
            _budget.Dispose();
            string allowed = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Epic.Reviews.Tests")) + Path.DirectorySeparatorChar;
            string target = Path.GetFullPath(_directory);
            if (!target.StartsWith(allowed, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Scenario cleanup escaped its owned temporary directory.");
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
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
