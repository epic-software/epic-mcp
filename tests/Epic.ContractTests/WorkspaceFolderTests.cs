using System.Text.Json;
using Epic.Configuration;
using Epic.Database.Migrations;
using Epic.Infra.Git;
using Epic.Infra.Sqlite;
using Epic.Mcp.Host;
using Epic.Modules.Workspace;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Verifies the workspace folder setting from the use case to the database row and the host's disk.
/// </summary>
/// <remarks>
/// The use case runs over the production storage registration and the production folder adapter, in a
/// temporary directory. Rows that a rule must distrust are written with SQL.
/// </remarks>
[Property("Requirement", "workspace-folder")]
public sealed class WorkspaceFolderTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private ServiceProvider Sut => Compose(Database);

    private static readonly string s_organization = WorkspaceCatalogScope.OrganizationId.ToString("D");

    private string Database => Path.Combine(_directory.Path, "epic.db");

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task Save_NewFolder_StoresTheNormalizedFolderAndCreatesTheLayout()
    {
        // Arrange
        Guid workspace = await ArrangeWorkspaceAsync("first");
        string folder = Path.Combine(_directory.Path, "lab");
        await using ServiceProvider provider = Sut;

        // Act
        WorkspaceFolderStatus actual = provider.GetRequiredService<WorkspaceFolders>()
            .Save(workspace, $" {folder}{Path.DirectorySeparatorChar} ", CancellationToken.None);

        // Assert
        await Assert.That(actual).IsEqualTo(new WorkspaceFolderStatus(folder, WorkspaceFolderState.Ready));
        await Assert.That(Directory.Exists(Path.Combine(folder, "repos"))).IsTrue();
        await Assert.That(Directory.Exists(Path.Combine(folder, "worktrees"))).IsTrue();
        await using ServiceProvider reopened = Sut;
        await Assert.That(reopened.GetRequiredService<WorkspaceFolders>().Read(workspace, CancellationToken.None)).IsEqualTo(actual);

        // Saving the same folder again changes nothing and is not an overlap with itself.
        await Assert.That(reopened.GetRequiredService<WorkspaceFolders>().Save(workspace, folder, CancellationToken.None)).IsEqualTo(actual);
    }

    [Test]
    public async Task Save_FolderWhoseParentIsMissing_IsRefusedAndCreatesNothing()
    {
        // Arrange
        Guid workspace = await ArrangeWorkspaceAsync("first");
        string parent = Path.Combine(_directory.Path, "missing");
        await using ServiceProvider provider = Sut;
        WorkspaceFolders folders = provider.GetRequiredService<WorkspaceFolders>();

        // Act
        Action act = () => folders.Save(workspace, Path.Combine(parent, "lab"), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(Directory.Exists(parent)).IsFalse();
        await Assert.That(folders.Read(workspace, CancellationToken.None)).IsEqualTo(new WorkspaceFolderStatus(null, WorkspaceFolderState.None));
    }

    [Test]
    [Arguments(@"\\server\share\lab")]
    [Arguments("//server/share/lab")]
    [Arguments(@"\\?\C:\lab")]
    [Arguments("lab")]
    public async Task Save_TextThatIsNoWorkspaceFolder_IsRefusedAndStoresNothing(string folder)
    {
        // Arrange
        Guid workspace = await ArrangeWorkspaceAsync("first");
        await using ServiceProvider provider = Sut;
        WorkspaceFolders folders = provider.GetRequiredService<WorkspaceFolders>();

        // Act
        Action act = () => folders.Save(workspace, folder, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(() => folders.Save(workspace, Path.GetPathRoot(_directory.Path), CancellationToken.None)).ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(folders.Read(workspace, CancellationToken.None)).IsEqualTo(new WorkspaceFolderStatus(null, WorkspaceFolderState.None));
    }

    [Test]
    [Arguments("same")]
    [Arguments("inside")]
    [Arguments("around")]
    public async Task Save_FolderThatOverlapsAnotherWorkspace_IsRefusedWithoutNamingItAndCreatesNothing(string position)
    {
        // Arrange
        Guid workspace = await ArrangeWorkspaceAsync("first");
        Guid other = await ArrangeWorkspaceAsync("secret", "Secret project");
        string around = Path.Combine(_directory.Path, "taken");
        string taken = Path.Combine(around, "lab");
        Directory.CreateDirectory(around);
        await using ServiceProvider provider = Sut;
        WorkspaceFolders folders = provider.GetRequiredService<WorkspaceFolders>();
        folders.Save(other, taken, CancellationToken.None);
        string candidate = position switch
        {
            "same" => taken,
            "inside" => Path.Combine(taken, "inner"),
            _ => around
        };

        // Act
        Action act = () => folders.Save(workspace, candidate, CancellationToken.None);

        // Assert
        WorkspaceSetupException error = (await Assert.That(act).ThrowsExactly<WorkspaceSetupException>())!;
        await Assert.That(error.Message).DoesNotContain("ecret");
        await Assert.That(error.Message).DoesNotContain(other.ToString("D"));
        await Assert.That(Directory.Exists(Path.Combine(taken, "inner"))).IsFalse();
        await Assert.That(Directory.Exists(Path.Combine(around, "repos"))).IsFalse();
        await Assert.That(folders.Read(workspace, CancellationToken.None)).IsEqualTo(new WorkspaceFolderStatus(null, WorkspaceFolderState.None));
        await Assert.That(folders.Read(other, CancellationToken.None)).IsEqualTo(new WorkspaceFolderStatus(taken, WorkspaceFolderState.Ready));
    }

    [Test]
    public async Task Save_ReplacedFolder_MovesNothingAndResolvesManagedCheckoutsBelowTheNewFolder()
    {
        // Arrange
        Guid workspace = await ArrangeWorkspaceAsync("first");
        Guid repository = await ArrangeCheckoutAsync(workspace, "Repository", null);
        string before = Path.Combine(_directory.Path, "before");
        string after = Path.Combine(_directory.Path, "after");
        await using ServiceProvider provider = Sut;
        WorkspaceFolders folders = provider.GetRequiredService<WorkspaceFolders>();
        IWorkspaceCheckoutLookup checkouts = provider.GetRequiredService<IWorkspaceCheckoutLookup>();
        folders.Save(workspace, before, CancellationToken.None);
        await Assert.That(checkouts.CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository))
            .IsEqualTo(Path.Combine(before, "repos", "Repository"));

        // Act
        WorkspaceFolderStatus actual = folders.Save(workspace, after, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsEqualTo(new WorkspaceFolderStatus(after, WorkspaceFolderState.Ready));
        await Assert.That(checkouts.CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository))
            .IsEqualTo(Path.Combine(after, "repos", "Repository"));
        await Assert.That(Directory.Exists(Path.Combine(before, "repos"))).IsTrue();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Save_BlankFolder_ClearsOnlyWhileNoManagedCheckoutExists(bool managed)
    {
        // Arrange
        Guid workspace = await ArrangeWorkspaceAsync("first");
        await ArrangeCheckoutAsync(workspace, "Repository", managed ? null : Path.Combine(_directory.Path, "elsewhere"));
        string folder = Path.Combine(_directory.Path, "lab");
        await using ServiceProvider provider = Sut;
        WorkspaceFolders folders = provider.GetRequiredService<WorkspaceFolders>();
        WorkspaceFolderStatus chosen = folders.Save(workspace, folder, CancellationToken.None);
        WorkspaceFolderStatus? cleared = null;

        // Act
        Action act = () => cleared = folders.Save(workspace, "  ", CancellationToken.None);

        // Assert
        if (managed)
        {
            await Assert.That(act).ThrowsExactly<WorkspaceSetupException>();
            await Assert.That(folders.Read(workspace, CancellationToken.None)).IsEqualTo(chosen);
            return;
        }

        act();

        await Assert.That(cleared).IsEqualTo(new WorkspaceFolderStatus(null, WorkspaceFolderState.None));
        await Assert.That(folders.Read(workspace, CancellationToken.None)).IsEqualTo(cleared);
        await Assert.That(Directory.Exists(Path.Combine(folder, "repos"))).IsTrue();
    }

    [Test]
    public async Task Read_FolderThatLeftTheDiskOrFailsTheRule_ReportsItsState()
    {
        // Arrange
        Guid workspace = await ArrangeWorkspaceAsync("first");
        string folder = Path.Combine(_directory.Path, "lab");
        await using ServiceProvider provider = Sut;
        WorkspaceFolders folders = provider.GetRequiredService<WorkspaceFolders>();
        folders.Save(workspace, folder, CancellationToken.None);
        Directory.Delete(folder, recursive: true);

        // Act
        WorkspaceFolderStatus? actual = folders.Read(workspace, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsEqualTo(new WorkspaceFolderStatus(folder, WorkspaceFolderState.Missing));
        await Assert.That(Directory.Exists(folder)).IsFalse();

        // A folder edited in the database into a remote location is not handed on.
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            await db.Database.ExecuteSqlAsync($"UPDATE Workspaces SET Folder = {@"\\attacker\share\lab"} WHERE WorkspaceId = {workspace.ToString("D")}");
        }

        await Assert.That(folders.Read(workspace, CancellationToken.None)).IsEqualTo(new WorkspaceFolderStatus(null, WorkspaceFolderState.Invalid));
    }

    [Test]
    public async Task ReadAndSave_UnknownWorkspace_FindNothingAndStoreNothing()
    {
        // Arrange
        await Epic.Testing.TestDatabase.CreateAsync(Database);
        var unknown = Guid.NewGuid();
        string folder = Path.Combine(_directory.Path, "lab");
        await using ServiceProvider provider = Sut;
        WorkspaceFolders folders = provider.GetRequiredService<WorkspaceFolders>();

        // Act
        WorkspaceFolderStatus? actual = folders.Read(unknown, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(() => folders.Save(unknown, folder, CancellationToken.None)).ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(Directory.Exists(folder)).IsFalse();
    }

    [Test]
    public async Task Storage_Save_JudgesOverlapAndClearingAgainInTheWrite()
    {
        // Arrange
        Guid first = await ArrangeWorkspaceAsync("first");
        Guid second = await ArrangeWorkspaceAsync("second");
        await ArrangeCheckoutAsync(second, "Repository", null);
        string taken = Path.Combine(_directory.Path, "taken");
        string own = Path.Combine(_directory.Path, "own");
        await using ServiceProvider provider = Sut;
        IWorkspaceFolderStorage storage = provider.GetRequiredService<IWorkspaceFolderStorage>();
        await Assert.That(storage.Save(first, WorkspaceLayout.Create(taken), CancellationToken.None)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        await Assert.That(storage.Save(second, WorkspaceLayout.Create(own), CancellationToken.None)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);

        // Act
        WorkspaceFolderSaveOutcome actual = storage.Save(second, WorkspaceLayout.Create(Path.Combine(taken, "inner")), CancellationToken.None);

        // Assert
        await Assert.That(actual).IsEqualTo(WorkspaceFolderSaveOutcome.FolderUnavailable);
        await Assert.That(storage.Save(second, null, CancellationToken.None)).IsEqualTo(WorkspaceFolderSaveOutcome.ManagedCheckouts);
        await Assert.That(storage.Save(Guid.NewGuid(), WorkspaceLayout.Create(Path.Combine(_directory.Path, "free")), CancellationToken.None)).IsEqualTo(WorkspaceFolderSaveOutcome.WorkspaceUnavailable);
        await Assert.That(storage.Find(second, CancellationToken.None)).IsEqualTo(new StoredWorkspaceFolder(own, true));
        await Assert.That(storage.OtherFolders(second, CancellationToken.None)).IsEquivalentTo(new[] { taken });
        await Assert.That(storage.Save(first, null, CancellationToken.None)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        await Assert.That(storage.Find(first, CancellationToken.None)).IsEqualTo(new StoredWorkspaceFolder(null, false));
    }

    [Test]
    public async Task Save_CaseVariantOfReservedFolder_FollowsTheActualVolume()
    {
        Guid first = await ArrangeWorkspaceAsync("first");
        Guid second = await ArrangeWorkspaceAsync("second");
        string original = Path.Combine(_directory.Path, "WorkspaceRoot");
        string variant = Path.Combine(_directory.Path, "workspaceroot");
        await using ServiceProvider provider = Sut;
        IWorkspaceFolderStorage storage = provider.GetRequiredService<IWorkspaceFolderStorage>();
        await Assert.That(storage.Save(first, WorkspaceLayout.Create(original), CancellationToken.None)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        bool sameDirectory = Directory.Exists(variant);

        WorkspaceFolderSaveOutcome accepted = storage.Save(second, WorkspaceLayout.Create(variant), CancellationToken.None);

        await Assert.That(accepted).IsEqualTo(sameDirectory ? WorkspaceFolderSaveOutcome.FolderUnavailable : WorkspaceFolderSaveOutcome.Saved);
        await Assert.That(storage.Find(second, CancellationToken.None)?.Folder).IsEqualTo(sameDirectory ? null : variant);
    }

    [Test]
    public async Task Save_ConcurrentClaimsForOneFolder_AdmitsOneWorkspace()
    {
        Guid first = await ArrangeWorkspaceAsync("first");
        Guid second = await ArrangeWorkspaceAsync("second");
        var layout = WorkspaceLayout.Create(Path.Combine(_directory.Path, "reserved"));
        await using ServiceProvider one = Sut;
        await using ServiceProvider two = Sut;
        WorkspaceFolderSaveOutcome[] results = await Task.WhenAll(
            Task.Run(() => one.GetRequiredService<IWorkspaceFolderStorage>().Save(first, layout, CancellationToken.None)),
            Task.Run(() => two.GetRequiredService<IWorkspaceFolderStorage>().Save(second, layout, CancellationToken.None)));

        await Assert.That(results.Where(accepted => accepted == WorkspaceFolderSaveOutcome.Saved)).HasSingleItem();
    }

    [Test]
    public async Task Save_DistinctPathsWithTheSameDirectoryIdentity_RefusesTheSecondClaim()
    {
        Guid first = await ArrangeWorkspaceAsync("first");
        Guid second = await ArrangeWorkspaceAsync("second");
        string original = Directory.CreateDirectory(Path.Combine(_directory.Path, "original")).FullName;
        string alias = Directory.CreateDirectory(Path.Combine(_directory.Path, "alias")).FullName;
        var files = new WorkspaceFolderFiles(path => DirectoryIdentity.Read(path == alias ? original : path));
        await using ServiceProvider provider = Compose(Database, files: files);
        IWorkspaceFolderStorage storage = provider.GetRequiredService<IWorkspaceFolderStorage>();

        await Assert.That(storage.Save(first, WorkspaceLayout.Create(original), CancellationToken.None)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        await Assert.That(storage.Save(second, WorkspaceLayout.Create(alias), CancellationToken.None)).IsEqualTo(WorkspaceFolderSaveOutcome.FolderUnavailable);
        await Assert.That(storage.Find(second, CancellationToken.None)?.Folder).IsNull();
        await Assert.That(Directory.Exists(Path.Combine(alias, "repos"))).IsFalse();
    }

    [Test]
    public async Task Registration_WorkspaceWithAChosenFolder_KeepsItsFolder()
    {
        // Arrange
        await Epic.Testing.TestDatabase.CreateAsync(Database);
        string folder = Path.Combine(_directory.Path, "lab");
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "first", "First");
        workspace.ChooseFolder(folder);
        await using ServiceProvider provider = Sut;

        // Act
        bool actual = provider.GetRequiredService<IWorkspaceRegistrationStorageService>()
            .TryRegister(workspace, new Dictionary<Guid, (string, string?)>(), CancellationToken.None);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(provider.GetRequiredService<IWorkspaceFolderStorage>().Find(workspace.Id, CancellationToken.None))
            .IsEqualTo(new StoredWorkspaceFolder(folder, false));
    }

    [Test]
    public async Task RegistrationAndSettings_ConcurrentClaims_CommitThroughTheSameRule(CancellationToken cancellationToken)
    {
        Guid existing = await ArrangeWorkspaceAsync("existing");
        var proposed = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "new", "New");
        var layout = WorkspaceLayout.Create(Path.Combine(_directory.Path, "shared"));
        proposed.ChooseFolder(layout.Folder);
        await using ServiceProvider registrationHost = Sut;
        await using ServiceProvider settingsHost = Sut;
        IWorkspaceFolderStorage settings = settingsHost.GetRequiredService<IWorkspaceFolderStorage>();
        IWorkspaceRegistrationStorageService registration = registrationHost.GetRequiredService<IWorkspaceRegistrationStorageService>();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<WorkspaceFolderSaveOutcome> setFolder = Task.Run(async () =>
        {
            await ready.Task.WaitAsync(cancellationToken);
            return settings.Save(existing, layout, cancellationToken);
        }, cancellationToken);
        Task<WorkspaceFolderSaveOutcome> createWorkspace = Task.Run(async () =>
        {
            await ready.Task.WaitAsync(cancellationToken);
            try
            {
                if (!registration.TryRegister(proposed, new Dictionary<Guid, (string, string?)>(), cancellationToken))
                {
                    throw new InvalidOperationException("The registration did not run.");
                }

                return WorkspaceFolderSaveOutcome.Saved;
            }
            catch (WorkspaceSetupException error)
            {
                await Assert.That(error.Message).Contains("overlaps");
                return WorkspaceFolderSaveOutcome.FolderUnavailable;
            }
        }, cancellationToken);

        ready.SetResult();
        await Assert.That(await Task.WhenAll(setFolder, createWorkspace)).IsEquivalentTo(
            new[] { WorkspaceFolderSaveOutcome.Saved, WorkspaceFolderSaveOutcome.FolderUnavailable });
        string?[] retained =
        [
            settings.Find(existing, cancellationToken)?.Folder,
            settings.Find(proposed.Id, cancellationToken)?.Folder
        ];
        await Assert.That(retained.Where(folder => folder == layout.Folder)).HasSingleItem();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Save_LiveLeaseOrPendingDeletion_ProtectsTheLayout(bool deletion, CancellationToken cancellationToken)
    {
        Guid workspace = await ArrangeWorkspaceAsync("existing");
        await using ServiceProvider provider = Sut;
        IWorkspaceFolderStorage folders = provider.GetRequiredService<IWorkspaceFolderStorage>();
        var layout = WorkspaceLayout.Create(Path.Combine(_directory.Path, "current"));
        await Assert.That(folders.Save(workspace, layout, cancellationToken)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        provider.GetRequiredService<IWorkspaceCheckoutStore>().Write(writer =>
        {
            if (deletion)
            {
                writer.SaveDeletion(new(Guid.NewGuid(), workspace, "checkout", layout.Folder, []));
            }
            else
            {
                writer.Save(CheckoutOperation.Begin(workspace, "checkout", CheckoutOperationKind.Change, null, Guid.NewGuid(), DateTimeOffset.UtcNow));
            }

            return true;
        }, cancellationToken);

        var destination = WorkspaceLayout.Create(Path.Combine(_directory.Path, "other"));
        await Assert.That(folders.Save(workspace, destination, cancellationToken)).IsEqualTo(WorkspaceFolderSaveOutcome.CheckoutWorkPending);
        await Assert.That(folders.Save(workspace, null, cancellationToken)).IsEqualTo(WorkspaceFolderSaveOutcome.CheckoutWorkPending);
        await Assert.That(folders.Save(workspace, layout, cancellationToken)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        await Assert.That(Directory.Exists(destination.Folder)).IsFalse();
    }

    [Test]
    public async Task SettingsPage_SavesAndReadsTheFolderOfOneWorkspace()
    {
        // Arrange
        Guid workspace = await ArrangeWorkspaceAsync("first");
        Guid other = await ArrangeWorkspaceAsync("second");
        string folder = Path.Combine(_directory.Path, "lab");
        await using ServiceProvider provider = Sut;
        SettingsTools tools = Tools(provider);

        // Act
        CallToolResult actual = await tools.Save(WorkspaceFolderSettings.OwnerId, Values(folder + Path.DirectorySeparatorChar), CancellationToken.None, workspace);

        // Assert
        await Assert.That(actual.IsError == true).IsFalse().Because(WorkspaceWire.Text(actual));
        await Assert.That(Shown(actual)).IsEqualTo(folder + " is Ready");
        await Assert.That(Shown(await tools.Get(WorkspaceFolderSettings.OwnerId, CancellationToken.None, workspace))).IsEqualTo(folder + " is Ready");
        await Assert.That(Shown(await tools.Get(WorkspaceFolderSettings.OwnerId, CancellationToken.None, other))).IsEqualTo("no folder is Not set");
        JsonElement page = await Assert.That((await tools.List(CancellationToken.None)).StructuredContent!.Value.GetProperty("pages").EnumerateArray()).HasSingleItem();
        await Assert.That(page.GetProperty("scope").GetString()).IsEqualTo("workspace");
        await Assert.That(page.GetProperty("fields").EnumerateArray().Select(field => field.GetProperty("editor").GetString()!))
            .IsEquivalentTo(new[] { "folder", "status" }, CollectionOrdering.Matching);

        // Saving null clears the folder and leaves the directories alone.
        await Assert.That(Shown(await tools.Save(WorkspaceFolderSettings.OwnerId, Values(null), CancellationToken.None, workspace))).IsEqualTo("no folder is Not set");
        await Assert.That(Directory.Exists(Path.Combine(folder, "repos"))).IsTrue();
    }

    [Test]
    public async Task SettingsPage_Save_DemandsWorkspaceWriteAndStoresNothingWithoutIt()
    {
        // Arrange
        Guid workspace = await ArrangeWorkspaceAsync("first");
        string folder = Path.Combine(_directory.Path, "lab");
        await using ServiceProvider provider = Sut;
        SettingsTools reader = Tools(provider, allowedActions: "workspace.read");

        // Act
        CallToolResult actual = await reader.Save(WorkspaceFolderSettings.OwnerId, Values(folder), CancellationToken.None, workspace);

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(Directory.Exists(folder)).IsFalse();
        await Assert.That(Shown(await reader.Get(WorkspaceFolderSettings.OwnerId, CancellationToken.None, workspace))).IsEqualTo("no folder is Not set");

        // Reading needs workspace.read just as much.
        SettingsTools outsider = Tools(provider, allowedActions: "index.read");
        await Assert.That((await outsider.Get(WorkspaceFolderSettings.OwnerId, CancellationToken.None, workspace)).IsError).IsTrue();
        await Assert.That((await outsider.List(CancellationToken.None)).StructuredContent!.Value.GetProperty("pages").EnumerateArray()).IsEmpty();
    }

    [Test]
    public async Task SettingsPage_Refusals_ReachTheCallerInWordsAndStoreNothing()
    {
        // Arrange
        Guid workspace = await ArrangeWorkspaceAsync("first");
        Guid other = await ArrangeWorkspaceAsync("second", "Secret name");
        string taken = Path.Combine(_directory.Path, "taken");
        await using ServiceProvider provider = Sut;
        SettingsTools tools = Tools(provider);
        await tools.Save(WorkspaceFolderSettings.OwnerId, Values(taken), CancellationToken.None, other);

        // Act
        CallToolResult actual = await tools.Save(WorkspaceFolderSettings.OwnerId, Values(Path.Combine(taken, "inner")), CancellationToken.None, workspace);

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(WorkspaceWire.Text(actual)).Contains("the folder of another workspace", StringComparison.Ordinal);
        await Assert.That(WorkspaceWire.Text(actual)).DoesNotContain("Secret name");
        await Assert.That(Directory.Exists(Path.Combine(taken, "inner"))).IsFalse();

        CallToolResult shape = await tools.Save(WorkspaceFolderSettings.OwnerId, JsonSerializer.SerializeToElement(new { folder = 5 }), CancellationToken.None, workspace);
        await Assert.That(WorkspaceWire.Text(shape)).Contains("Provide the folder as text, or as null to clear it.", StringComparison.Ordinal);
        CallToolResult unknown = await tools.Get(WorkspaceFolderSettings.OwnerId, CancellationToken.None, Guid.NewGuid());
        await Assert.That(WorkspaceWire.Text(unknown)).Contains("This workspace is not available on this Epic host.", StringComparison.Ordinal);
        CallToolResult unscoped = await tools.Save(WorkspaceFolderSettings.OwnerId, Values(taken), CancellationToken.None);
        await Assert.That(WorkspaceWire.Text(unscoped)).Contains("Provide workspaceId", StringComparison.Ordinal);
        await Assert.That(new[] { shape.IsError, unknown.IsError, unscoped.IsError }).IsEquivalentTo(new bool?[] { true, true, true });
        await Assert.That(Shown(await tools.Get(WorkspaceFolderSettings.OwnerId, CancellationToken.None, workspace))).IsEqualTo("no folder is Not set");
    }

    [Test]
    public async Task SettingsPage_WorkspaceOutsideTheHostsLimit_IsRefusedLikeAnUnknownWorkspace()
    {
        // Arrange
        Guid permitted = await ArrangeWorkspaceAsync("first");
        Guid hidden = await ArrangeWorkspaceAsync("second");
        string folder = Path.Combine(_directory.Path, "lab");
        await using ServiceProvider provider = Compose(Database, WorkspaceAccess.Only(permitted));
        SettingsTools tools = Tools(provider);
        string unknown = WorkspaceWire.Text(await tools.Save(WorkspaceFolderSettings.OwnerId, Values(folder), CancellationToken.None, Guid.NewGuid()));

        // Act
        CallToolResult actual = await tools.Save(WorkspaceFolderSettings.OwnerId, Values(folder), CancellationToken.None, hidden);

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(WorkspaceWire.Text(actual)).IsEqualTo(unknown);
        await Assert.That((await tools.Get(WorkspaceFolderSettings.OwnerId, CancellationToken.None, hidden)).IsError).IsTrue();
        await Assert.That(Directory.Exists(folder)).IsFalse();
        await Assert.That(Shown(await tools.Save(WorkspaceFolderSettings.OwnerId, Values(folder), CancellationToken.None, permitted))).IsEqualTo(folder + " is Ready");
    }

    // The folder page over the production use case, as the Workspace module composes it.
    private static SettingsTools Tools(ServiceProvider provider, string? allowedActions = null) => new(
        new ConfigurationCatalog([], [new WorkspaceFolderSettings(provider.GetRequiredService<WorkspaceFolders>())], new SqliteSettingsStorageService("unused")),
        new CapabilityAuthorization(allowedActions));

    private static JsonElement Values(string? folder) => JsonSerializer.SerializeToElement(new { folder });

    // The two values the page shows, in words, so a failed comparison reads as a sentence.
    private static string Shown(CallToolResult result)
    {
        JsonElement values = result.StructuredContent!.Value;
        return (values.GetProperty("folder").GetString() ?? "no folder") + " is " + values.GetProperty("state").GetString();
    }

    private async Task<Guid> ArrangeWorkspaceAsync(string code, string? name = null)
    {
        if (!File.Exists(Database))
        {
            await Epic.Testing.TestDatabase.CreateAsync(Database);
        }

        var workspace = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(Database);
        db.InsertWorkspace(workspace.ToString("D"), s_organization, code, name ?? code);
        return workspace;
    }

    private async Task<Guid> ArrangeCheckoutAsync(Guid workspace, string name, string? path)
    {
        var repository = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(Database);
        db.InsertRepository(repository.ToString("D"), s_organization, workspace.ToString("D"), "Local");
        db.InsertCheckout(repository.ToString("D"), workspace.ToString("D"), s_organization, name, name.ToUpperInvariant(), path);
        return repository;
    }

    private static ServiceProvider Compose(string path, WorkspaceAccess? access = null, IWorkspaceFolderFiles? files = null)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, access ?? WorkspaceAccess.Unrestricted);
        services.AddSingleton(files ?? new WorkspaceFolderFiles());
        services.AddSingleton<WorkspaceFolders>();
        return services.BuildServiceProvider();
    }
}
