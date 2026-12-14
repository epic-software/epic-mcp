using Epic.Index.Data.Sql;
using Epic.Modules.Index;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that the Index module works on the storage its host supplies and opens no SQLite database then.
/// </summary>
[Property("Requirement", "database-connection-policy")]
public sealed class IndexModuleStorageTests
{
    [Test]
    public async Task ConfigureServices_StorageSuppliedByHost_RegistersThatStorageAndNoSqliteStore()
    {
        // Arrange
        var storage = new RecordingStorage();
        var module = new IndexModule(storage);
        var services = new ServiceCollection();

        // Act
        module.ConfigureServices(services);

        // Assert
        await Assert.That(storage.Configured).IsSameReferenceAs(services);
        await Assert.That(services.Count(IsOfSqliteStorage)).IsEqualTo(0);
    }

    [Test]
    public async Task InitializeAsync_StorageSuppliedByHost_ChecksThatStorageWithTheServicesAndTokenOfTheHost()
    {
        // Arrange
        var storage = new RecordingStorage();
        var module = new IndexModule(storage);
        await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        using var caller = new CancellationTokenSource();

        // Act
        await module.InitializeAsync(services, caller.Token);

        // Assert
        await Assert.That(storage.Initialized).IsSameReferenceAs(services);
        await Assert.That(storage.InitializedWith).IsEqualTo(caller.Token);
    }

    [Test]
    public async Task InitializeAsync_StorageThatIsNotReady_PassesTheFailureOfTheStorageOn()
    {
        // Arrange
        var failure = new InvalidOperationException("The storage is not prepared.");
        var module = new IndexModule(new RecordingStorage { Failure = failure });
        await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();

        // Act
        Func<Task> act = () => module.InitializeAsync(services, CancellationToken.None).AsTask();

        // Assert
        InvalidOperationException? thrown = await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(thrown).IsSameReferenceAs(failure);
    }

    [Test]
    public async Task Constructor_NoStorage_IsRefused()
    {
        // Arrange
        Action act = () => _ = new IndexModule((IIndexStorageProvider)null!);

        // Act and assert
        ArgumentNullException? thrown = await Assert.That(act).ThrowsExactly<ArgumentNullException>();
        await Assert.That(thrown!.ParamName).IsEqualTo("storage");
    }

    // A service whose implementation, or whose service type, comes from the SQLite adapter of the module.
    private static bool IsOfSqliteStorage(ServiceDescriptor descriptor) =>
        descriptor.ServiceType.Assembly == typeof(IndexSqlRegistration).Assembly
        || descriptor.ImplementationType?.Assembly == typeof(IndexSqlRegistration).Assembly
        || descriptor.ServiceType.GenericTypeArguments.Any(argument => argument.Assembly == typeof(IndexSqlRegistration).Assembly);

    private sealed class RecordingStorage : IIndexStorageProvider
    {
        public IServiceCollection? Configured { get; private set; }

        public IServiceProvider? Initialized { get; private set; }

        public CancellationToken InitializedWith { get; private set; }

        public Exception? Failure { get; init; }

        public void ConfigureServices(IServiceCollection services) => Configured = services;

        public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
        {
            Initialized = services;
            InitializedWith = cancellationToken;
            return Failure is null ? ValueTask.CompletedTask : ValueTask.FromException(Failure);
        }
    }
}
