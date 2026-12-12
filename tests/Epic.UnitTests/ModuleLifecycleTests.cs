using Epic.Mcp;
using Epic.Mcp.Hosting;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.UnitTests;

/// <summary>
/// Verifies the order, the bookkeeping and the failure codes of the registration and initialization every host shares.
/// </summary>
public sealed class ModuleLifecycleTests
{
    private const string First = "module-one";
    private const string Second = "module-two";

    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Each module registers its services and then its primitives before the next module registers anything.
    /// </summary>
    [Test]
    [EpicRequirement("static-composition")]
    public async Task Register_TwoModules_RegistersServicesThenPrimitivesInCompositionOrder()
    {
        // Arrange
        var calls = new List<string>();
        LifecycleModule[] modules = [new(First, calls), new(Second, calls)];
        var services = new ServiceCollection();

        // Act
        ModuleLifecycle.Register(modules, services, services.AddMcpServer(), new CapabilityRegistry(modules));

        // Assert
        await Assert.That(calls).IsEquivalentTo(
            new[] { $"{First}:services", $"{First}:primitives", $"{Second}:services", $"{Second}:primitives" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// The registry is told how many service descriptors each module added, per module.
    /// </summary>
    [Test]
    [EpicRequirement("static-composition")]
    public async Task Register_ModulesAddDifferentNumbersOfServices_RecordsTheCountOfEachModule()
    {
        // Arrange
        LifecycleModule[] modules = [new(First, []) { ServicesToAdd = 1 }, new(Second, []) { ServicesToAdd = 3 }];
        var services = new ServiceCollection();
        var registry = new CapabilityRegistry(modules);

        // Act
        ModuleLifecycle.Register(modules, services, services.AddMcpServer(), registry);

        // Assert
        await Assert.That(registry.ServiceRegistrationCounts.Count).IsEqualTo(2);
        await Assert.That(registry.ServiceRegistrationCounts[First]).IsEqualTo(1);
        await Assert.That(registry.ServiceRegistrationCounts[Second]).IsEqualTo(3);
    }

    /// <summary>
    /// A module registers on the collection and the builder of the host, not on copies.
    /// </summary>
    [Test]
    [EpicRequirement("static-composition")]
    public async Task Register_OneModule_HandsItTheCollectionAndTheBuilderOfTheHost()
    {
        // Arrange
        var module = new LifecycleModule(First, []);
        var services = new ServiceCollection();
        IMcpServerBuilder server = services.AddMcpServer();

        // Act
        ModuleLifecycle.Register([module], services, server, new CapabilityRegistry([module]));

        // Assert
        await Assert.That(module.ConfiguredServices).IsSameReferenceAs(services);
        await Assert.That(module.ConfiguredServer).IsSameReferenceAs(server);
    }

    /// <summary>
    /// A registration failure names the module, keeps the cause and stops before the next module.
    /// </summary>
    /// <param name="failingStage">The registration step of the second module that fails.</param>
    [Test]
    [EpicRequirement("static-composition")]
    [Arguments("services")]
    [Arguments("primitives")]
    public async Task Register_SecondModuleFails_ReportsMod020WithTheCauseAndSkipsLaterModules(string failingStage)
    {
        // Arrange
        const string third = "module-three";
        var calls = new List<string>();
        var cause = new InvalidOperationException("registration defect");
        LifecycleModule[] modules = [new(First, calls), new(Second, calls) { FailingStage = failingStage, Failure = cause }, new(third, calls)];
        var services = new ServiceCollection();
        IMcpServerBuilder server = services.AddMcpServer();
        var registry = new CapabilityRegistry(modules);

        // Act
        Action act = () => ModuleLifecycle.Register(modules, services, server, registry);

        // Assert
        ModuleException error = (await Assert.That(act).ThrowsExactly<ModuleException>())!;
        await Assert.That(error.Code).IsEqualTo("MOD020");
        await Assert.That(error.Message).Contains($"'{Second}'");
        await Assert.That(error.InnerException).IsSameReferenceAs(cause);
        await Assert.That(calls).DoesNotContain($"{third}:services");
    }

    /// <summary>
    /// A cancelled registration stays a cancellation, so the host can report an interrupted start as one.
    /// </summary>
    [Test]
    [EpicRequirement("static-composition")]
    public async Task Register_ModuleIsCancelled_PropagatesTheCancellationUnwrapped()
    {
        // Arrange
        var cause = new OperationCanceledException("stopping");
        var module = new LifecycleModule(First, []) { FailingStage = "services", Failure = cause };
        var services = new ServiceCollection();
        IMcpServerBuilder server = services.AddMcpServer();
        var registry = new CapabilityRegistry([module]);

        // Act
        Action act = () => ModuleLifecycle.Register([module], services, server, registry);

        // Assert
        OperationCanceledException error = (await Assert.That(act).ThrowsExactly<OperationCanceledException>())!;
        await Assert.That(error).IsSameReferenceAs(cause);
    }

    /// <summary>
    /// Every module is initialized once, in composition order, and only then is the host ready.
    /// </summary>
    [Test]
    [EpicRequirement("static-composition")]
    public async Task InitializeAsync_TwoModules_InitializesEachOnceInOrderAndPublishesReadiness()
    {
        // Arrange
        var calls = new List<string>();
        LifecycleModule[] modules = [new(First, calls), new(Second, calls)];
        var registry = new CapabilityRegistry(modules);
        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();

        // Act
        await ModuleLifecycle.InitializeAsync(modules, provider, registry, new RecordingLogger(), CancellationToken.None);

        // Assert
        await Assert.That(calls).IsEquivalentTo(new[] { $"{First}:initialize", $"{Second}:initialize" }, CollectionOrdering.Matching);
        await Assert.That(registry.InitializationCounts.Count).IsEqualTo(2);
        await Assert.That(registry.InitializationCounts[First]).IsEqualTo(1);
        await Assert.That(registry.InitializationCounts[Second]).IsEqualTo(1);
        await Assert.That(registry.Ready).IsTrue();
    }

    /// <summary>
    /// While one module is still initializing, the next has not started and the host is not ready.
    /// </summary>
    [Test]
    [EpicRequirement("static-composition")]
    public async Task InitializeAsync_FirstModuleStillInitializing_HoldsTheNextModuleAndReadiness()
    {
        // Arrange
        var calls = new List<string>();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        LifecycleModule[] modules = [new(First, calls) { Initialization = pending.Task }, new(Second, calls)];
        var registry = new CapabilityRegistry(modules);
        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();

        // Act
        Task initialization = ModuleLifecycle.InitializeAsync(modules, provider, registry, new RecordingLogger(), CancellationToken.None);

        // Assert
        await Assert.That(initialization.IsCompleted).IsFalse();
        await Assert.That(calls).IsEquivalentTo(new[] { $"{First}:initialize" }, CollectionOrdering.Matching);
        await Assert.That(registry.InitializationCounts).IsEmpty();
        await Assert.That(registry.Ready).IsFalse();

        pending.SetResult();
        await initialization.WaitAsync(s_bound);
    }

    /// <summary>
    /// A module initializes with the provider of the host and the token the host passed.
    /// </summary>
    [Test]
    [EpicRequirement("static-composition")]
    public async Task InitializeAsync_OneModule_ForwardsTheProviderAndTheCallerToken()
    {
        // Arrange
        var module = new LifecycleModule(First, []);
        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
        using var stopping = new CancellationTokenSource();

        // Act
        await ModuleLifecycle.InitializeAsync([module], provider, new CapabilityRegistry([module]), new RecordingLogger(), stopping.Token);

        // Assert
        await Assert.That(module.InitializedWith).IsSameReferenceAs(provider);
        await Assert.That(module.InitializedToken).IsEqualTo(stopping.Token);
    }

    /// <summary>
    /// An initialization failure is classified by its cause, names the module and keeps the cause.
    /// </summary>
    /// <param name="cause">The failure of the second module.</param>
    /// <param name="code">The code an operator is told.</param>
    [Test]
    [EpicRequirement("static-composition")]
    [MethodDataSource(nameof(InitializationFailures))]
    public async Task InitializeAsync_SecondModuleFails_ReportsTheCodeOfTheCauseWithTheModule(Exception cause, string code)
    {
        // Arrange
        LifecycleModule[] modules = [new(First, []), new(Second, []) { FailingStage = "initialize", Failure = cause }];
        var registry = new CapabilityRegistry(modules);
        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();

        // Act
        Func<Task> act = () => ModuleLifecycle.InitializeAsync(modules, provider, registry, new RecordingLogger(), CancellationToken.None);

        // Assert
        ModuleException error = (await Assert.That(act).ThrowsExactly<ModuleException>())!;
        await Assert.That(error.Code).IsEqualTo(code);
        await Assert.That(error.Message).Contains($"'{Second}'");
        await Assert.That(error.InnerException).IsSameReferenceAs(cause);
    }

    /// <summary>
    /// After a failure the host is not ready, the failed module is not recorded and later modules are not initialized.
    /// </summary>
    [Test]
    [EpicRequirement("static-composition")]
    public async Task InitializeAsync_SecondModuleFails_LeavesTheHostNotReadyAndSkipsLaterModules()
    {
        // Arrange
        const string third = "module-three";
        var calls = new List<string>();
        LifecycleModule[] modules =
        [
            new(First, calls),
            new(Second, calls) { FailingStage = "initialize", Failure = new InvalidOperationException("initialization defect") },
            new(third, calls)
        ];
        var registry = new CapabilityRegistry(modules);
        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();

        // Act
        Func<Task> act = () => ModuleLifecycle.InitializeAsync(modules, provider, registry, new RecordingLogger(), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<ModuleException>();
        await Assert.That(registry.Ready).IsFalse();
        await Assert.That(registry.InitializationCounts.Keys).IsEquivalentTo(new[] { First });
        await Assert.That(calls).DoesNotContain($"{third}:initialize");
    }

    /// <summary>
    /// A cancelled initialization stays a cancellation and does not publish readiness.
    /// </summary>
    [Test]
    [EpicRequirement("static-composition")]
    public async Task InitializeAsync_ModuleIsCancelled_PropagatesTheCancellationAndStaysNotReady()
    {
        // Arrange
        var cause = new OperationCanceledException("stopping");
        var module = new LifecycleModule(First, []) { FailingStage = "initialize", Failure = cause };
        var registry = new CapabilityRegistry([module]);
        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();

        // Act
        Func<Task> act = () => ModuleLifecycle.InitializeAsync([module], provider, registry, new RecordingLogger(), CancellationToken.None);

        // Assert
        OperationCanceledException error = (await Assert.That(act).ThrowsExactly<OperationCanceledException>())!;
        await Assert.That(error).IsSameReferenceAs(cause);
        await Assert.That(registry.Ready).IsFalse();
    }

    /// <summary>
    /// The startup log names each initialized module in a field, in the order they were initialized.
    /// </summary>
    [Test]
    [EpicRequirement("static-composition")]
    public async Task InitializeAsync_TwoModules_LogsTheIdentifierOfEachInitializedModule()
    {
        // Arrange
        LifecycleModule[] modules = [new(First, []), new(Second, [])];
        var logger = new RecordingLogger();
        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();

        // Act
        await ModuleLifecycle.InitializeAsync(modules, provider, new CapabilityRegistry(modules), logger, CancellationToken.None);

        // Assert
        await Assert.That(logger.Levels).IsEquivalentTo(new[] { LogLevel.Information, LogLevel.Information }, CollectionOrdering.Matching);
        await Assert.That(logger.ModuleIds).IsEquivalentTo(new object?[] { First, Second }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// The causes an operator can meet at initialization, each with the code it is reported under.
    /// </summary>
    /// <returns>A missing, unloadable or malformed module assembly as MOD020, any other failure as MOD030.</returns>
    public static IEnumerable<Func<(Exception Cause, string Code)>> InitializationFailures()
    {
        yield return () => (new FileNotFoundException("assembly missing"), "MOD020");
        yield return () => (new FileLoadException("assembly not loadable"), "MOD020");
        yield return () => (new BadImageFormatException("assembly malformed"), "MOD020");
        yield return () => (new InvalidOperationException("initialization defect"), "MOD030");
    }

    private sealed class LifecycleModule(string id, List<string> calls) : IMcpModule
    {
        internal int ServicesToAdd { get; init; }
        internal string? FailingStage { get; init; }
        internal Exception? Failure { get; init; }
        internal Task Initialization { get; init; } = Task.CompletedTask;
        internal IServiceCollection? ConfiguredServices { get; private set; }
        internal IMcpServerBuilder? ConfiguredServer { get; private set; }
        internal IServiceProvider? InitializedWith { get; private set; }
        internal CancellationToken InitializedToken { get; private set; }

        public string Id => id;
        public IReadOnlyCollection<McpFeature> Features => [];
        public IReadOnlyCollection<ModuleCapability> Capabilities => [];

        public void ConfigureServices(IServiceCollection services)
        {
            Enter("services");
            ConfiguredServices = services;
            for (int index = 0; index < ServicesToAdd; index++)
            {
                services.AddSingleton(new Marker());
            }
        }

        public void ConfigureMcp(IMcpServerBuilder server)
        {
            Enter("primitives");
            ConfiguredServer = server;
        }

        public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
        {
            Enter("initialize");
            InitializedWith = services;
            InitializedToken = cancellationToken;
            return new(Initialization);
        }

        private void Enter(string stage)
        {
            calls.Add($"{id}:{stage}");
            if (stage == FailingStage)
            {
                throw Failure!;
            }
        }
    }

    private sealed class Marker;

    private sealed class RecordingLogger : ILogger
    {
        internal List<LogLevel> Levels { get; } = [];
        internal List<object?> ModuleIds { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Levels.Add(logLevel);
            var fields = (IReadOnlyList<KeyValuePair<string, object?>>)state!;
            ModuleIds.Add(fields.Single(field => field.Key == "ModuleId").Value);
        }
    }
}
