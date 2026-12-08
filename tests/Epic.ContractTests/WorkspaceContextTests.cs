using Epic.Database.Migrations;
using Epic.Infra.Git;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Exercises link inheritance and access restrictions against a temporary Workspace database.
/// </summary>
[Property("Requirement", "workspace-context-links")]
public sealed class WorkspaceContextTests
{
    private static Task<Fixture> Sut => Fixture.Create();

    [Test]
    public async Task FirstChatLink_InitializesProjectAndUnlinkedChatsInheritAfterRestartWithoutBeingPinned()
    {
        // Arrange
        await using Fixture fixture = await Sut;
        fixture.Links.Link(fixture.First, Context("first"), "thread", default);
        await AssertSelection(fixture.Links.Resolve(Context("new"), default), fixture.First, "project");
        await AssertSelection(fixture.Links.Resolve(Context("existing"), default), fixture.First, "project");

        // Act
        WorkspaceContextBinding[] actual = fixture.Store.Read(WorkspaceCatalogScope.OrganizationId, [new("host/account", "thread", "new")], default);

        // Assert
        await Assert.That(actual).IsEmpty();
        await using ServiceProvider reopened = Fixture.Services(fixture.Database);
        await AssertSelection(reopened.GetRequiredService<WorkspaceContextLinks>().Resolve(Context("new"), default), fixture.First, "project");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ContextMutation_CancellationAfterCommit_ReturnsCommittedSelection(bool unlink)
    {
        await using Fixture fixture = await Sut;
        WorkspaceContextInput context = Context("commit");
        if (unlink)
        {
            fixture.Links.Link(fixture.First, context, "thread", default);
        }

        using var request = new CancellationTokenSource();
        var links = new WorkspaceContextLinks(new CancelAfterCommit(fixture.Store, request), fixture.Catalog, fixture.Recent);
        WorkspaceContextSelection selection = unlink ? links.Unlink(context, "thread", request.Token)
            : links.Link(fixture.First, context, "thread", request.Token);

        await Assert.That(request.IsCancellationRequested).IsTrue();
        await AssertSelection(selection, fixture.First, unlink ? "project" : "thread");
        await Assert.That(fixture.Links.Resolve(context, default)).IsEqualTo(selection);
    }

    [Test]
    public async Task ChatException_DoesNotChangeProjectAndProjectChangesPreserveExplicitChatLinks()
    {
        // Arrange
        await using Fixture fixture = await Sut;
        fixture.Links.Link(fixture.First, Context("anchor"), "thread", default);

        // Act
        fixture.Links.Link(fixture.Second, Context("exception"), "thread", default);

        // Assert
        await AssertSelection(fixture.Links.Resolve(Context("ordinary"), default), fixture.First, "project");
        await AssertSelection(fixture.Links.Resolve(Context("exception"), default), fixture.Second, "thread");
        fixture.Links.Link(fixture.Second, Context("ordinary"), "project", default);
        await AssertSelection(fixture.Links.Resolve(Context("ordinary"), default), fixture.Second, "project");
        await AssertSelection(fixture.Links.Resolve(Context("anchor"), default), fixture.First, "thread");
        await AssertSelection(fixture.Links.Resolve(Context("exception"), default), fixture.Second, "thread");
    }

    [Test]
    public async Task UnlinkingAnExceptionRestoresInheritanceAndUnlinkingProjectPreservesChatLinks()
    {
        // Arrange
        await using Fixture fixture = await Sut;
        fixture.Links.Link(fixture.First, Context("anchor"), "thread", default);
        fixture.Links.Link(fixture.Second, Context("exception"), "thread", default);
        await AssertSelection(fixture.Links.Unlink(Context("exception"), "thread", default), fixture.First, "project");
        await AssertSelection(fixture.Links.Unlink(Context("exception"), "thread", default), fixture.First, "project");
        fixture.Links.Unlink(Context("ordinary"), "project", default);

        // Act
        Guid? actual = fixture.Links.Resolve(Context("exception"), default).WorkspaceId;

        // Assert
        await Assert.That(actual).IsNull();
        await AssertSelection(fixture.Links.Resolve(Context("anchor"), default), fixture.First, "thread");
    }

    [Test]
    public async Task Contexts_AreIsolatedByAuthorityScopeCaseProjectAndOrganization()
    {
        // Arrange
        await using Fixture fixture = await Sut;
        fixture.Links.Link(fixture.First, Context("same"), "thread", default);

        // Act
        Guid? actual = fixture.Links.Resolve(new("other/account", "same", "project"), default).WorkspaceId;

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(fixture.Links.Resolve(new("host/account", "SAME", "other-project"), default).WorkspaceId).IsNull();
        await Assert.That(fixture.Links.Resolve(new("host/account", null, "same"), default).WorkspaceId).IsNull();
        await Assert.That(fixture.Store.Read(Guid.NewGuid(), [new("host/account", "thread", "same")], default)).IsEmpty();
        await Assert.That(fixture.Links.Resolve(null, default).WorkspaceId).IsNull();
    }

    [Test]
    public async Task InvalidDestinationContextAndCancellationLeaveNoBindingOrProjectDefault()
    {
        // Arrange
        await using Fixture fixture = await Sut;

        // Act
        Func<WorkspaceContextSelection> act = () => fixture.Links.Link(Guid.NewGuid(), Context("invalid"), "thread", default);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(() => fixture.Links.Link(fixture.First, new("host/account"), "thread", default)).ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(() => fixture.Links.Link(fixture.First, new("host/account", null, "project"), "thread", default)).ThrowsExactly<WorkspaceSetupException>();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.That(() => fixture.Links.Link(fixture.First, Context("cancelled"), "thread", cancelled.Token)).ThrowsExactly<OperationCanceledException>();
        await Assert.That(() => fixture.Links.Resolve(Context("cancelled"), cancelled.Token)).ThrowsExactly<OperationCanceledException>();
        await Assert.That(fixture.Links.Resolve(Context("other"), default).WorkspaceId).IsNull();
        var missing = Guid.NewGuid();
        WorkspaceStorageException error = (await Assert.That(() => fixture.Store.Link(
            new(WorkspaceCatalogScope.OrganizationId, missing, new("host/account", "thread", "foreign")),
            new(WorkspaceCatalogScope.OrganizationId, missing, new("host/account", "project", "project")), default)).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(error.OutcomeUnknown).IsFalse();
        await Assert.That(error.InnerException).IsTypeOf<DbUpdateException>();
        await Assert.That(fixture.Links.Resolve(Context("other"), default).WorkspaceId).IsNull();
    }

    [Test]
    public async Task ConcurrentFirstLinks_RetainBothChatDestinationsAndExactlyOneProjectDefault()
    {
        // Arrange
        await using Fixture fixture = await Sut;
        await Task.WhenAll(
            Task.Run(() => fixture.Links.Link(fixture.First, Context("first"), "thread", default)),
            Task.Run(() => fixture.Links.Link(fixture.Second, Context("second"), "thread", default)));

        // Act
        WorkspaceContextSelection inherited = fixture.Links.Resolve(Context("third"), default);

        // Assert
        await Assert.That(new Guid?[] { fixture.First, fixture.Second }).Contains(inherited.WorkspaceId);
        await Assert.That(inherited.Source).IsEqualTo("project");
        await AssertSelection(fixture.Links.Resolve(Context("first"), default), fixture.First, "thread");
        await AssertSelection(fixture.Links.Resolve(Context("second"), default), fixture.Second, "thread");
        await Assert.That(fixture.Store.Read(WorkspaceCatalogScope.OrganizationId, [new("host/account", "project", "project")], default)).HasSingleItem();
    }

    [Test]
    public async Task ExistingThreadException_SurvivesTheFirstProjectDefault()
    {
        // Arrange
        await using Fixture fixture = await Sut;
        fixture.Links.Link(fixture.Second, new("host/account", "existing-exception"), "thread", default);

        // Act
        Guid? actual = fixture.Links.Resolve(Context("ordinary"), default).WorkspaceId;

        // Assert
        await Assert.That(actual).IsNull();
        fixture.Links.Link(fixture.First, Context("anchor"), "thread", default);
        await AssertSelection(fixture.Links.Resolve(Context("ordinary"), default), fixture.First, "project");
        await AssertSelection(fixture.Links.Resolve(Context("existing-exception"), default), fixture.Second, "thread");
    }

    /// <summary>
    /// A host cannot replace or delete a hidden destination by naming the same external context.
    /// </summary>
    [Test]
    [Arguments("thread", false)]
    [Arguments("thread", true)]
    [Arguments("project", false)]
    [Arguments("project", true)]
    public async Task RestrictedHost_ExistingHiddenBinding_RemainsUnchanged(string scope, bool unlink)
    {
        // Arrange
        await using Fixture fixture = await Sut;
        WorkspaceContextInput context = Context("hidden");
        fixture.Links.Link(fixture.Second, context, scope, default);
        await using ServiceProvider restricted = Fixture.Services(fixture.Database, WorkspaceAccess.Only(fixture.First));
        WorkspaceContextLinks links = restricted.GetRequiredService<WorkspaceContextLinks>();

        // Act
        Action act = () =>
        {
            if (unlink)
            {
                links.Unlink(context, scope, default);
            }
            else
            {
                links.Link(fixture.First, context, scope, default);
            }
        };

        // Assert
        WorkspaceSetupException error = (await Assert.That(act).ThrowsExactly<WorkspaceSetupException>())!;

        await Assert.That(error.Message).IsEqualTo("The existing workspace binding is not available to this Epic host.");
        await AssertSelection(fixture.Links.Resolve(context, default), fixture.Second, scope);
    }

    /// <summary>
    /// A visible chat exception can be created without replacing its hidden inherited project default.
    /// </summary>
    [Test]
    public async Task RestrictedHost_NewChatException_PreservesHiddenProjectDefault()
    {
        // Arrange
        await using Fixture fixture = await Sut;
        fixture.Links.Link(fixture.Second, Context("anchor"), "project", default);
        await using ServiceProvider restricted = Fixture.Services(fixture.Database, WorkspaceAccess.Only(fixture.First));

        // Act
        WorkspaceContextLinks links = restricted.GetRequiredService<WorkspaceContextLinks>();

        // Assert
        await AssertSelection(links.Link(fixture.First, Context("exception"), "thread", default), fixture.First, "thread");

        await AssertSelection(fixture.Links.Resolve(Context("ordinary"), default), fixture.Second, "project");
        await AssertSelection(fixture.Links.Resolve(Context("exception"), default), fixture.First, "thread");
    }

    /// <summary>
    /// Workspace restrictions still allow replacement and removal of bindings the host owns.
    /// </summary>
    [Test]
    public async Task RestrictedHost_VisibleBinding_CanBeReplacedAndRemoved()
    {
        // Arrange
        await using Fixture fixture = await Sut;
        fixture.Links.Link(fixture.First, new("host/account", "visible"), "thread", default);
        await using ServiceProvider restricted = Fixture.Services(fixture.Database, WorkspaceAccess.Only(fixture.First, fixture.Second));
        WorkspaceContextLinks links = restricted.GetRequiredService<WorkspaceContextLinks>();
        var context = new WorkspaceContextInput("host/account", "visible");

        await AssertSelection(links.Link(fixture.Second, context, "thread", default), fixture.Second, "thread");

        // Act
        Guid? actual = links.Unlink(context, "thread", default).WorkspaceId;

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(fixture.Links.Resolve(context, default).WorkspaceId).IsNull();
    }

    [Test, Property("Requirement", "workspace-recent-selection")]
    public async Task Launch_UnlinkedChatOfTheSameAccount_RestoresTheLastSelectionAfterRestartWithoutLinking()
    {
        // Arrange
        await using Fixture fixture = await Sut;
        fixture.Links.Remember(fixture.Second, new("host/account", "chooser"), default);
        await using ServiceProvider reopened = Fixture.Services(fixture.Database);
        WorkspaceContextLinks links = reopened.GetRequiredService<WorkspaceContextLinks>();
        var chat = new WorkspaceContextInput("host/account", "new-chat");

        // Act
        WorkspaceLaunchSelection actual = reopened.GetRequiredService<WorkspaceLaunch>().Resolve(null, chat, [fixture.First, fixture.Second], default);

        // Assert
        await Assert.That(actual).IsEqualTo(new WorkspaceLaunchSelection.Selected(fixture.Second, WorkspaceLaunchSource.Recent));
        await Assert.That(links.Resolve(chat, default).WorkspaceId).IsNull();
    }

    /// <summary>
    /// A sole workspace keeps its implicit origin even when a recent choice was saved.
    /// </summary>
    [Test, Property("Requirement", "workspace-recent-selection")]
    public async Task Launch_SoleWorkspaceWithASavedSelection_StaysTheImplicitChoice()
    {
        // Arrange
        await using Fixture fixture = await Sut;
        var chat = new WorkspaceContextInput("host/account", "new-chat");
        fixture.Links.Remember(fixture.First, new("host/account", "chooser"), default);

        // Act
        WorkspaceLaunchSelection actual = fixture.Launch.Resolve(null, chat, [fixture.First], default);

        // Assert
        await Assert.That(actual).IsEqualTo(new WorkspaceLaunchSelection.Selected(fixture.First, WorkspaceLaunchSource.Sole));
    }

    [Test, Property("Requirement", "workspace-recent-selection")]
    [Arguments(WorkspaceLaunchSource.Explicit)]
    [Arguments(WorkspaceLaunchSource.Thread)]
    [Arguments(WorkspaceLaunchSource.Project)]
    public async Task Launch_NamedOrLinkedWorkspace_WinsOverTheLastSelection(WorkspaceLaunchSource source)
    {
        // Arrange
        await using Fixture fixture = await Sut;
        WorkspaceContextInput chat = Context("chat");
        fixture.Links.Remember(fixture.Second, Context("chooser"), default);
        if (source != WorkspaceLaunchSource.Explicit)
        {
            fixture.Links.Link(fixture.First, chat, source == WorkspaceLaunchSource.Thread ? "thread" : "project", default);
        }

        // Act
        WorkspaceLaunchSelection actual = fixture.Launch.Resolve(source == WorkspaceLaunchSource.Explicit ? fixture.First : null,
            chat, [fixture.First, fixture.Second], default);

        // Assert
        await Assert.That(actual).IsEqualTo(new WorkspaceLaunchSelection.Selected(fixture.First, source));
    }

    [Test, Property("Requirement", "workspace-recent-selection")]
    public async Task Launch_UnavailableExplicitWorkspace_DoesNotOpenTheSoleLinkedWorkspace()
    {
        await using Fixture fixture = await Sut;
        WorkspaceContextInput chat = Context("chat");
        fixture.Links.Link(fixture.First, chat, "thread", default);

        WorkspaceLaunchSelection actual = fixture.Launch.Resolve(fixture.Second, chat, [fixture.First], default);

        await Assert.That(actual).IsEqualTo(new WorkspaceLaunchSelection.Unavailable(fixture.Second, WorkspaceLaunchSource.Explicit));
    }

    [Test]
    public async Task ReadEntry_ProjectBindingCommittedDuringLaunch_OpensTheNewWorkspace()
    {
        await using Fixture fixture = await Sut;
        var third = Guid.NewGuid();
        var store = new BeforeBindingRead(fixture.Store, () =>
        {
            var workspace = new WorkspaceAggregate(third, WorkspaceCatalogScope.OrganizationId, "workspace-3", "Workspace 3");
            if (!fixture.Registration.TryRegister(workspace, new Dictionary<Guid, (string, string?)>(), default))
            {
                throw new InvalidOperationException("The new workspace could not be registered.");
            }
            fixture.Links.Link(third, Context("new-link"), "project", default);
        });
        var links = new WorkspaceContextLinks(store, fixture.Catalog, fixture.Recent);
        var launch = new WorkspaceLaunch(links, fixture.Recent, new WorkspaceRegistration(fixture.Registration, new RepositoryFolderBrowser()));

        (WorkspaceEntry entry, WorkspaceLaunchSelection selection) = launch.ReadEntry(null, Context("new-chat"), default);

        await Assert.That(entry.Workspace?.Id).IsEqualTo(third);
        await Assert.That(selection).IsEqualTo(new WorkspaceLaunchSelection.Selected(third, WorkspaceLaunchSource.Project));
    }

    /// <summary>
    /// The selection belongs to one host account. A host without a context has the installation's own selection.
    /// </summary>
    [Test, Property("Requirement", "workspace-recent-selection")]
    public async Task Launch_AnotherAccountOrNoContext_DoesNotGetTheSelectionOfThisAccount()
    {
        // Arrange
        await using Fixture fixture = await Sut;
        Guid[] available = [fixture.First, fixture.Second];
        var other = new WorkspaceContextInput("host/another-account", "new-chat");
        fixture.Links.Remember(fixture.Second, new("host/account", "chooser"), default);

        // Act
        WorkspaceLaunchSelection beforeLocalSelection = fixture.Launch.Resolve(null, null, available, default);
        fixture.Links.Remember(fixture.First, null, default);

        // Assert
        await Assert.That(fixture.Launch.Resolve(null, other, available, default)).IsEqualTo(new WorkspaceLaunchSelection.Unselected());
        await Assert.That(beforeLocalSelection).IsEqualTo(new WorkspaceLaunchSelection.Unselected());
        await Assert.That(fixture.Launch.Resolve(null, null, available, default))
            .IsEqualTo(new WorkspaceLaunchSelection.Selected(fixture.First, WorkspaceLaunchSource.Recent));
        await Assert.That(fixture.Launch.Resolve(null, new("host/account", "new-chat"), available, default))
            .IsEqualTo(new WorkspaceLaunchSelection.Selected(fixture.Second, WorkspaceLaunchSource.Recent));
    }

    [Test, Property("Requirement", "workspace-recent-selection")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Launch_LastSelectionThatTheHostCannotOpen_SelectsNothing(bool restricted)
    {
        // Arrange
        await using Fixture fixture = await Sut;
        var third = Guid.NewGuid();
        await Assert.That(fixture.Registration.TryRegister(new WorkspaceAggregate(third, WorkspaceCatalogScope.OrganizationId, "workspace-2", "Workspace 2"),
            new Dictionary<Guid, (string, string?)>(), default)).IsTrue();
        fixture.Links.Remember(fixture.Second, new("host/account", "chooser"), default);
        var unlinked = new WorkspaceContextInput("host/account", "new-chat");
        await using ServiceProvider host = Fixture.Services(fixture.Database, restricted ? WorkspaceAccess.Only(fixture.First, third) : null);

        // Act
        // The restricted host is not told about the hidden selection. The other host sees a catalog that no longer offers it.
        WorkspaceLaunchSelection actual = host.GetRequiredService<WorkspaceLaunch>().Resolve(null, unlinked,
            restricted ? [fixture.First, fixture.Second, third] : [fixture.First, third], default);

        // Assert
        await Assert.That(actual).IsEqualTo(new WorkspaceLaunchSelection.Unselected());
    }

    /// <summary>
    /// What the link tools refuse is refused here too, so no selection is kept under an identity that no launch resolves.
    /// </summary>
    [Test, Property("Requirement", "workspace-recent-selection")]
    [Arguments("", "thread")]
    [Arguments(" ", "thread")]
    [Arguments("long", "thread")]
    [Arguments("host/account", null)]
    public async Task Remember_ContextThatALinkRefuses_IsRefusedAndRetainsNothing(string authority, string? thread)
    {
        // Arrange
        await using Fixture fixture = await Sut;
        var context = new WorkspaceContextInput(authority == "long" ? new string('a', 257) : authority, thread);

        // Act
        Action act = () => fixture.Links.Remember(fixture.First, context, default);

        // Assert
        if (thread is null)
        {
            await Assert.That(act).ThrowsExactly<WorkspaceSetupException>();
        }
        else
        {
            await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
        }

        await Assert.That(fixture.Recent.Read(WorkspaceCatalogScope.OrganizationId, null, default)).IsNull();
        await Assert.That(fixture.Recent.Read(WorkspaceCatalogScope.OrganizationId, context.Authority, default)).IsNull();
    }

    [Test, Property("Requirement", "workspace-recent-selection")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Remember_WorkspaceTheHostCannotOpen_IsRefusedAndKeepsTheEarlierSelection(bool restricted)
    {
        // Arrange
        await using Fixture fixture = await Sut;
        var context = new WorkspaceContextInput("host/account", "chooser");
        fixture.Links.Remember(fixture.First, context, default);
        await using ServiceProvider host = Fixture.Services(fixture.Database, restricted ? WorkspaceAccess.Only(fixture.First) : null);
        WorkspaceContextLinks links = host.GetRequiredService<WorkspaceContextLinks>();

        // Act
        Action act = () => links.Remember(restricted ? fixture.Second : Guid.NewGuid(), context, default);

        // Assert
        WorkspaceSetupException error = (await Assert.That(act).ThrowsExactly<WorkspaceSetupException>())!;
        await Assert.That(error.Message).IsEqualTo("The workspace is not registered in this installation.");
        await Assert.That(fixture.Recent.Read(WorkspaceCatalogScope.OrganizationId, context.Authority, default)).IsEqualTo(fixture.First);
    }

    private static WorkspaceContextInput Context(string thread) => new("host/account", thread, "project");
    private static async Task AssertSelection(WorkspaceContextSelection selection, Guid workspace, string scope)
    {
        await Assert.That(selection.WorkspaceId).IsEqualTo(workspace);
        await Assert.That(selection.Source).IsEqualTo(scope);
    }

    private sealed class BeforeBindingRead(IWorkspaceContextStorageService store, Action beforeRead) : IWorkspaceContextStorageService
    {
        public WorkspaceContextBinding[] Read(Guid organizationId, WorkspaceContextReference[] references, CancellationToken cancellationToken)
        {
            beforeRead();
            return store.Read(organizationId, references, cancellationToken);
        }

        public void Link(WorkspaceContextBinding binding, WorkspaceContextBinding? projectDefault, CancellationToken cancellationToken) =>
            store.Link(binding, projectDefault, cancellationToken);

        public void Unlink(Guid organizationId, WorkspaceContextReference reference, CancellationToken cancellationToken) =>
            store.Unlink(organizationId, reference, cancellationToken);
    }

    private sealed class CancelAfterCommit(IWorkspaceContextStorageService store, CancellationTokenSource request) : IWorkspaceContextStorageService
    {
        public WorkspaceContextBinding[] Read(Guid organizationId, WorkspaceContextReference[] references, CancellationToken cancellationToken) =>
            store.Read(organizationId, references, cancellationToken);

        public void Link(WorkspaceContextBinding binding, WorkspaceContextBinding? projectDefault, CancellationToken cancellationToken)
        {
            store.Link(binding, projectDefault, cancellationToken);
            request.Cancel();
        }

        public void Unlink(Guid organizationId, WorkspaceContextReference reference, CancellationToken cancellationToken)
        {
            store.Unlink(organizationId, reference, cancellationToken);
            request.Cancel();
        }
    }

    private sealed class Fixture(TemporaryDirectory directory, string database, ServiceProvider provider, Guid first, Guid second) : IAsyncDisposable
    {
        public string Database => database;
        public Guid First => first;
        public Guid Second => second;
        public WorkspaceLaunch Launch => provider.GetRequiredService<WorkspaceLaunch>();
        public WorkspaceContextLinks Links => provider.GetRequiredService<WorkspaceContextLinks>();
        public IWorkspaceContextStorageService Store => provider.GetRequiredService<IWorkspaceContextStorageService>();
        public IWorkspaceCatalogQueryService Catalog => provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        public IWorkspaceRecentSelectionStorageService Recent => provider.GetRequiredService<IWorkspaceRecentSelectionStorageService>();
        public IWorkspaceRegistrationStorageService Registration => provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        public static ServiceProvider Services(string database, WorkspaceAccess? access = null)
        {
            var services = new ServiceCollection();
            services.AddWorkspacePersistence(database, access);
            services.AddSingleton<WorkspaceContextLinks>();
            services.AddSingleton<WorkspaceLaunch>();
            services.AddSingleton<WorkspaceRegistration>();
            services.AddSingleton<IRepositoryFolders, RepositoryFolderBrowser>();
            return services.BuildServiceProvider();
        }
        public static async Task<Fixture> Create()
        {
            var directory = new TemporaryDirectory();
            var database = Path.Combine(directory.Path, "epic.db");
            await Epic.Testing.TestDatabase.CreateAsync(database);
            ServiceProvider provider = Services(database);
            IWorkspaceRegistrationStorageService registration = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
            Guid[] ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
            for (var index = 0; index < ids.Length; index++)
            {
                await Assert.That(registration.TryRegister(new WorkspaceAggregate(ids[index], WorkspaceCatalogScope.OrganizationId, "workspace-" + index, "Workspace " + index),
                    new Dictionary<Guid, (string, string?)>(), default)).IsTrue();
            }
            return new(directory, database, provider, ids[0], ids[1]);
        }
        public async ValueTask DisposeAsync()
        {
            await provider.DisposeAsync();
            directory.Dispose();
        }
    }
}
