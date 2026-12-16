using System.Diagnostics;
using Epic.Database.Migrations;
using Epic.Infra.Git;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Workspace;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

[Property("Requirement", "workspace-setup")]
public sealed class WorkspaceToolCancellationTests
{
    private static WorkspaceModule Sut => new();

    [Test]
    public async Task Launch_FailedReadback_KeepsTheSameDraftAvailableForRecovery(CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        var storage = new CommittedRegistrationStorage();
        var registration = new WorkspaceRegistration(storage, new RepositoryFolderBrowser());
        Guid draftId = registration.Entry(create: true, cancellationToken).DraftId!.Value;
        var args = new { draftId, name = "Registered", repositories = Array.Empty<WorkspaceRepositoryInput>() };
        Task<CallToolResult> Launch() => RegisteredTools.InvokeAsync(Sut, services =>
        {
            services.AddWorkspacePersistence(Path.Combine(directory.Path, "epic.db"), WorkspaceAccess.Unrestricted);
            services.AddSingleton<IWorkspaceRegistrationStorageService>(storage);
            services.AddSingleton<IRepositoryFolders, RepositoryFolderBrowser>();
            services.AddSingleton(registration);
            services.AddSingleton<WorkspaceContextLinks>();
            services.AddSingleton<WorkspaceLaunch>();
            services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
        }, "workspace_launch", args, cancellationToken);

        CallToolResult failed = await Launch();
        await Assert.That(failed.IsError).IsTrue();
        await Assert.That(ToolResults.WriteOutcomeOf(failed)).IsEqualTo(WriteOutcome.Unknown);

        CallToolResult recovered = await Launch();
        await Assert.That(recovered.StructuredContent!.Value.GetProperty("id").GetGuid()).IsEqualTo(draftId);
        await Assert.That(storage.Drafts).IsEquivalentTo(new[] { draftId, draftId }, CollectionOrdering.Matching);
        await Assert.That(storage.Commits).IsEqualTo(1);
    }

    [Test]
    [Arguments("workspace_open")]
    [Arguments("workspace_create")]
    public async Task InvokeAsync_CancellationDuringRegistrationRead_ReachesStorage(string tool, CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var storage = new CancelingRegistrationStorage(request);

        // Act
        Func<Task> invoke = () => RegisteredTools.InvokeAsync(Sut, services =>
        {
            services.AddWorkspacePersistence(Path.Combine(directory.Path, "epic.db"), WorkspaceAccess.Unrestricted);
            services.AddSingleton<IWorkspaceRegistrationStorageService>(storage);
            services.AddSingleton<IRepositoryFolders, RepositoryFolderBrowser>();
            services.AddSingleton<WorkspaceRegistration>();
            services.AddSingleton<WorkspaceContextLinks>();
            services.AddSingleton<WorkspaceLaunch>();
            services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
        }, tool, new { }, request.Token);

        // Assert
        await Assert.That(invoke).Throws<OperationCanceledException>();
        await Assert.That(storage.ReadTokens).IsEquivalentTo([request.Token], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Cancellation during the checkout query aborts the real SQLite read.
    /// </summary>
    [Test]
    public async Task List_CheckoutQueryIsCanceled_AbortsRegistrationRead(CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        string database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(database, cancellationToken: cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(database, new Guid("10000000-0000-0000-0000-000000000002"), cancellationToken: cancellationToken);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var probe = new CheckoutQueryCancellation(database, request);
        using IDisposable listener = DiagnosticListener.AllListeners.Subscribe(probe);
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(database, WorkspaceAccess.Unrestricted);
        await using ServiceProvider provider = services.BuildServiceProvider();

        IWorkspaceRegistrationStorageService storage = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        await Assert.That(() => storage.List(WorkspaceCatalogScope.OrganizationId, request.Token)).Throws<OperationCanceledException>();
        await Assert.That(probe.CheckoutQueries).IsEqualTo(1);
        await Assert.That(probe.CheckoutReads).IsEqualTo(1);
    }

    private sealed class CheckoutQueryCancellation(string database, CancellationTokenSource request)
        : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        internal int CheckoutQueries { get; private set; }
        internal int CheckoutReads { get; private set; }

        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "Microsoft.EntityFrameworkCore")
            {
                _subscription = listener.Subscribe(this, name => name == RelationalEventId.CommandExecuted.Name || name == RelationalEventId.DataReaderClosing.Name);
            }
        }

        private IDisposable? _subscription;

        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value.Value is CommandExecutedEventData { Command: { } command }
                && command.Connection?.DataSource == database
                && command.CommandText.Contains("WorkspaceRepositories", StringComparison.Ordinal))
            {
                CheckoutQueries++;
                request.Cancel();
            }
            if (value.Value is DataReaderClosingEventData closing && closing.Command.Connection?.DataSource == database
                && closing.Command.CommandText.Contains("WorkspaceRepositories", StringComparison.Ordinal))
            {
                CheckoutReads += closing.ReadCount;
            }
        }

        public void OnCompleted() => Dispose();
        public void OnError(Exception error) => Dispose();
        public void Dispose() => _subscription?.Dispose();
    }

    private sealed class CancelingRegistrationStorage(CancellationTokenSource request) : IWorkspaceRegistrationStorageService
    {
        internal List<CancellationToken> ReadTokens { get; } = [];

        public RegisteredWorkspace[] List(Guid organizationId, CancellationToken cancellationToken = default)
        {
            ReadTokens.Add(cancellationToken);
            request.Cancel();
            return [];
        }

        public bool CanCreateWorkspace => true;

        public Guid CreateSetupDraft(TimeSpan lifetime, CancellationToken cancellationToken) => Guid.NewGuid();

        public WorkspaceSetupRegistrationOutcome RegisterSetup(WorkspaceAggregate workspace,
            IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, bool foldersAvailable, CancellationToken cancellationToken) =>
            TryRegister(workspace, checkouts, cancellationToken)
                ? WorkspaceSetupRegistrationOutcome.Saved : WorkspaceSetupRegistrationOutcome.DifferentRegistration;

        public bool TryRegister(WorkspaceAggregate workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class CommittedRegistrationStorage : IWorkspaceRegistrationStorageService
    {
        private RegisteredWorkspace? _registered;
        private bool _failedReadback;
        internal List<Guid> Drafts { get; } = [];
        internal int Commits { get; private set; }
        public bool CanCreateWorkspace => true;

        public Guid CreateSetupDraft(TimeSpan lifetime, CancellationToken cancellationToken) => Guid.NewGuid();

        public WorkspaceSetupRegistrationOutcome RegisterSetup(WorkspaceAggregate workspace,
            IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, bool foldersAvailable, CancellationToken cancellationToken) =>
            TryRegister(workspace, checkouts, cancellationToken)
                ? WorkspaceSetupRegistrationOutcome.Saved : WorkspaceSetupRegistrationOutcome.DifferentRegistration;

        public RegisteredWorkspace[] List(Guid organizationId, CancellationToken cancellationToken = default)
        {
            if (_registered is null)
            {
                return [];
            }
            if (!_failedReadback)
            {
                _failedReadback = true;
                throw new WorkspaceStorageException(false);
            }

            return [_registered];
        }

        public bool TryRegister(WorkspaceAggregate workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts,
            CancellationToken cancellationToken)
        {
            Drafts.Add(workspace.Id);
            if (_registered is null)
            {
                _registered = new(workspace.Id, workspace.Code, workspace.Name, []);
                Commits++;
            }

            return _registered.Id == workspace.Id;
        }
    }
}
