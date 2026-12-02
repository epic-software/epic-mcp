using Epic.Database.Migrations;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

[Trait("Requirement", "workspace-context-links")]
public sealed class WorkspaceContextTests
{
    [Fact]
    public async Task FirstChatLink_InitializesProjectAndUnlinkedChatsInheritAfterRestartWithoutBeingPinned()
    {
        await using Fixture fixture = await Fixture.Create();
        fixture.Links.Link(fixture.First, Context("first"), "thread", default);
        AssertSelection(fixture.Links.Resolve(Context("new"), default), fixture.First, "project");
        AssertSelection(fixture.Links.Resolve(Context("existing"), default), fixture.First, "project");
        Assert.Empty(fixture.Store.Read(WorkspaceCatalogScope.OrganizationId, [new("host/account", "thread", "new")], default));
        await using ServiceProvider reopened = Fixture.Services(fixture.Database);
        AssertSelection(reopened.GetRequiredService<WorkspaceContextLinks>().Resolve(Context("new"), default), fixture.First, "project");
    }

    [Fact]
    public async Task ChatException_DoesNotChangeProjectAndProjectChangesPreserveExplicitChatLinks()
    {
        await using Fixture fixture = await Fixture.Create();
        fixture.Links.Link(fixture.First, Context("anchor"), "thread", default);
        fixture.Links.Link(fixture.Second, Context("exception"), "thread", default);
        AssertSelection(fixture.Links.Resolve(Context("ordinary"), default), fixture.First, "project");
        AssertSelection(fixture.Links.Resolve(Context("exception"), default), fixture.Second, "thread");
        fixture.Links.Link(fixture.Second, Context("ordinary"), "project", default);
        AssertSelection(fixture.Links.Resolve(Context("ordinary"), default), fixture.Second, "project");
        AssertSelection(fixture.Links.Resolve(Context("anchor"), default), fixture.First, "thread");
        AssertSelection(fixture.Links.Resolve(Context("exception"), default), fixture.Second, "thread");
    }

    [Fact]
    public async Task UnlinkingAnExceptionRestoresInheritanceAndUnlinkingProjectPreservesChatLinks()
    {
        await using Fixture fixture = await Fixture.Create();
        fixture.Links.Link(fixture.First, Context("anchor"), "thread", default);
        fixture.Links.Link(fixture.Second, Context("exception"), "thread", default);
        AssertSelection(fixture.Links.Unlink(Context("exception"), "thread", default), fixture.First, "project");
        AssertSelection(fixture.Links.Unlink(Context("exception"), "thread", default), fixture.First, "project");
        fixture.Links.Unlink(Context("ordinary"), "project", default);
        Assert.Null(fixture.Links.Resolve(Context("exception"), default).WorkspaceId);
        AssertSelection(fixture.Links.Resolve(Context("anchor"), default), fixture.First, "thread");
    }

    [Fact]
    public async Task Contexts_AreIsolatedByAuthorityScopeCaseProjectAndOrganization()
    {
        await using Fixture fixture = await Fixture.Create();
        fixture.Links.Link(fixture.First, Context("same"), "thread", default);
        Assert.Null(fixture.Links.Resolve(new("other/account", "same", "project"), default).WorkspaceId);
        Assert.Null(fixture.Links.Resolve(new("host/account", "SAME", "other-project"), default).WorkspaceId);
        Assert.Null(fixture.Links.Resolve(new("host/account", null, "same"), default).WorkspaceId);
        Assert.Empty(fixture.Store.Read(Guid.NewGuid(), [new("host/account", "thread", "same")], default));
        Assert.Null(fixture.Links.Resolve(null, default).WorkspaceId);
    }

    [Fact]
    public async Task InvalidDestinationContextAndCancellationLeaveNoBindingOrProjectDefault()
    {
        await using Fixture fixture = await Fixture.Create();
        Assert.Throws<WorkspaceSetupException>(() => fixture.Links.Link(Guid.NewGuid(), Context("invalid"), "thread", default));
        Assert.Throws<WorkspaceSetupException>(() => fixture.Links.Link(fixture.First, new("host/account"), "thread", default));
        Assert.Throws<WorkspaceSetupException>(() => fixture.Links.Link(fixture.First, new("host/account", null, "project"), "thread", default));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => fixture.Links.Link(fixture.First, Context("cancelled"), "thread", cancelled.Token));
        Assert.Throws<OperationCanceledException>(() => fixture.Links.Resolve(Context("cancelled"), cancelled.Token));
        Assert.Null(fixture.Links.Resolve(Context("other"), default).WorkspaceId);
        var missing = Guid.NewGuid();
        Assert.Throws<DbUpdateException>(() => fixture.Store.Link(
            new(WorkspaceCatalogScope.OrganizationId, missing, new("host/account", "thread", "foreign")),
            new(WorkspaceCatalogScope.OrganizationId, missing, new("host/account", "project", "project")), default));
        Assert.Null(fixture.Links.Resolve(Context("other"), default).WorkspaceId);
    }

    [Fact]
    public async Task ConcurrentFirstLinks_RetainBothChatDestinationsAndExactlyOneProjectDefault()
    {
        await using Fixture fixture = await Fixture.Create();
        await Task.WhenAll(
            Task.Run(() => fixture.Links.Link(fixture.First, Context("first"), "thread", default)),
            Task.Run(() => fixture.Links.Link(fixture.Second, Context("second"), "thread", default)));
        WorkspaceContextSelection inherited = fixture.Links.Resolve(Context("third"), default);
        Assert.Contains(inherited.WorkspaceId, new Guid?[] { fixture.First, fixture.Second });
        Assert.Equal("project", inherited.Source);
        AssertSelection(fixture.Links.Resolve(Context("first"), default), fixture.First, "thread");
        AssertSelection(fixture.Links.Resolve(Context("second"), default), fixture.Second, "thread");
        Assert.Single(fixture.Store.Read(WorkspaceCatalogScope.OrganizationId, [new("host/account", "project", "project")], default));
    }

    [Fact]
    public async Task ExistingThreadException_SurvivesTheFirstProjectDefault()
    {
        await using Fixture fixture = await Fixture.Create();
        fixture.Links.Link(fixture.Second, new("host/account", "existing-exception"), "thread", default);
        Assert.Null(fixture.Links.Resolve(Context("ordinary"), default).WorkspaceId);
        fixture.Links.Link(fixture.First, Context("anchor"), "thread", default);
        AssertSelection(fixture.Links.Resolve(Context("ordinary"), default), fixture.First, "project");
        AssertSelection(fixture.Links.Resolve(Context("existing-exception"), default), fixture.Second, "thread");
    }

    /// <summary>
    /// A host cannot replace or delete a hidden destination by naming the same external context.
    /// </summary>
    [Theory]
    [InlineData("thread", false)]
    [InlineData("thread", true)]
    [InlineData("project", false)]
    [InlineData("project", true)]
    public async Task RestrictedHost_ExistingHiddenBinding_RemainsUnchanged(string scope, bool unlink)
    {
        await using Fixture fixture = await Fixture.Create();
        WorkspaceContextInput context = Context("hidden");
        fixture.Links.Link(fixture.Second, context, scope, default);
        await using ServiceProvider restricted = Fixture.Services(fixture.Database, WorkspaceAccess.Only(fixture.First));
        WorkspaceContextLinks links = restricted.GetRequiredService<WorkspaceContextLinks>();

        ArgumentException error = Assert.Throws<ArgumentException>(() =>
        {
            if (unlink)
            {
                links.Unlink(context, scope, default);
            }
            else
            {
                links.Link(fixture.First, context, scope, default);
            }
        });

        // The module shows this message to the caller. The retained row is no argument, so no parameter is named.
        Assert.Equal("The existing workspace binding is not available to this Epic host.", error.Message);
        Assert.Null(error.ParamName);
        AssertSelection(fixture.Links.Resolve(context, default), fixture.Second, scope);
    }

    /// <summary>
    /// A visible chat exception can be created without replacing its hidden inherited project default.
    /// </summary>
    [Fact]
    public async Task RestrictedHost_NewChatException_PreservesHiddenProjectDefault()
    {
        await using Fixture fixture = await Fixture.Create();
        fixture.Links.Link(fixture.Second, Context("anchor"), "project", default);
        await using ServiceProvider restricted = Fixture.Services(fixture.Database, WorkspaceAccess.Only(fixture.First));
        WorkspaceContextLinks links = restricted.GetRequiredService<WorkspaceContextLinks>();

        AssertSelection(links.Link(fixture.First, Context("exception"), "thread", default), fixture.First, "thread");

        AssertSelection(fixture.Links.Resolve(Context("ordinary"), default), fixture.Second, "project");
        AssertSelection(fixture.Links.Resolve(Context("exception"), default), fixture.First, "thread");
    }

    /// <summary>
    /// Workspace restrictions still allow replacement and removal of bindings the host owns.
    /// </summary>
    [Fact]
    public async Task RestrictedHost_VisibleBinding_CanBeReplacedAndRemoved()
    {
        await using Fixture fixture = await Fixture.Create();
        fixture.Links.Link(fixture.First, new("host/account", "visible"), "thread", default);
        await using ServiceProvider restricted = Fixture.Services(fixture.Database, WorkspaceAccess.Only(fixture.First, fixture.Second));
        WorkspaceContextLinks links = restricted.GetRequiredService<WorkspaceContextLinks>();
        var context = new WorkspaceContextInput("host/account", "visible");

        AssertSelection(links.Link(fixture.Second, context, "thread", default), fixture.Second, "thread");
        Assert.Null(links.Unlink(context, "thread", default).WorkspaceId);
        Assert.Null(fixture.Links.Resolve(context, default).WorkspaceId);
    }

    private static WorkspaceContextInput Context(string thread) => new("host/account", thread, "project");
    private static void AssertSelection(WorkspaceContextSelection selection, Guid workspace, string scope)
    {
        Assert.Equal(workspace, selection.WorkspaceId);
        Assert.Equal(scope, selection.Source);
    }

    private sealed class Fixture(TemporaryDirectory directory, string database, ServiceProvider provider, Guid first, Guid second) : IAsyncDisposable
    {
        public string Database => database;
        public Guid First => first;
        public Guid Second => second;
        public WorkspaceContextLinks Links => provider.GetRequiredService<WorkspaceContextLinks>();
        public IWorkspaceContextStorageService Store => provider.GetRequiredService<IWorkspaceContextStorageService>();
        public static ServiceProvider Services(string database, WorkspaceAccess? access = null)
        {
            var services = new ServiceCollection();
            services.AddWorkspacePersistence(database, access);
            services.AddSingleton<WorkspaceContextLinks>();
            return services.BuildServiceProvider();
        }
        public static async Task<Fixture> Create()
        {
            var directory = new TemporaryDirectory();
            var database = Path.Combine(directory.Path, "epic.db");
            await EpicDatabaseMigrator.ApplyAsync(database);
            ServiceProvider provider = Services(database);
            IWorkspaceRegistrationStorageService registration = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
            Guid[] ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
            for (var index = 0; index < ids.Length; index++)
            {
                Assert.True(registration.TryRegister(new WorkspaceAggregate(ids[index], WorkspaceCatalogScope.OrganizationId, "workspace-" + index, "Workspace " + index),
                    new Dictionary<Guid, (string, string?)>(), default));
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
