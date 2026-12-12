using Epic.Database.Maintenance;
using Epic.Database.Migrations;
using Epic.Infra.Git;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

public sealed class WorkspaceDeletionTests
{
    [Test]
    [Arguments(false, null)]
    [Arguments(true, null)]
    [Arguments(false, "ContentRevisions")]
    [Arguments(false, "Indexes")]
    [Arguments(false, "DesignerDomains")]
    [Arguments(false, "Workspaces")]
    [EpicRequirement("workspace-deletion-storage")]
    public async Task Delete_PreservesCollidingDataAndRollsBackOnFailure(bool upgrade, string? failAtTable, CancellationToken cancellationToken)
    {
        using var fixture = new TemporaryDirectory();
        string database = upgrade ? Path.Combine(fixture.Path, "previous.db") : await PrepareAsync(fixture, cancellationToken);
        if (upgrade)
        {
            await SchemaUpgradeFixture.PrepareAsync(database, SchemaUpgradeFixture.BeforeDeletionHardening, cancellationToken);
        }

        await using ServiceProvider services = Services(database);
        var registration = new WorkspaceRegistration(services.GetRequiredService<IWorkspaceRegistrationStorageService>(), new RepositoryFolderBrowser());
        string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        string provider = Guid.NewGuid().ToString("D");
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        Guid workspace;
        Guid survivor;
        if (upgrade)
        {
            workspace = Guid.NewGuid();
            survivor = Guid.NewGuid();
            db.InsertWorkspace(workspace.ToString("D"), organization, workspace.ToString("N")[..20], "Delete target");
            db.InsertWorkspace(survivor.ToString("D"), organization, survivor.ToString("N")[..20], "Keep workspace");
        }
        else
        {
            workspace = registration.Entry(create: true, cancellationToken).DraftId!.Value;
            registration.Launch(workspace, "Delete target", [], cancellationToken);
            survivor = registration.Entry(create: true, cancellationToken).DraftId!.Value;
            registration.Launch(survivor, "Keep workspace", [], cancellationToken);
        }
        db.InsertProvider(provider, organization, "AzureDevOps", "https://dev.azure.com/example/");
        foreach (Guid workspaceId in new[] { workspace, survivor })
        {
            string owner = workspaceId.ToString("D");
            string repo = Guid.NewGuid().ToString("D");
            string domain = Guid.NewGuid().ToString("D");
            string folder = Guid.NewGuid().ToString("D");
            string flag = Guid.NewGuid().ToString("D");
            db.InsertRepository(repo, organization, owner, "Local", "repo");
            db.InsertContextBinding(organization, "tests", "thread", owner, owner);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO WorkspaceProviderConnections VALUES ({owner}, {provider}, {organization});
                INSERT INTO WorkspaceRecentSelections (OrganizationId, Authority, WorkspaceId) VALUES ({organization}, {owner}, {owner});
                INSERT INTO Indexes VALUES ({owner}, 'index', 'Index', 'Description');
                INSERT INTO IndexFolders VALUES ({folder}, {owner}, 'index', 'Folder', 'FOLDER');
                INSERT INTO IndexDocuments VALUES ({owner}, 'index', 'doc', {folder}, 'doc.md', 'DOC.MD', 'Document', '', 1, 'digest');
                INSERT INTO IndexDocumentPayloads VALUES ({owner}, 'index', 'doc', X'61');
                INSERT INTO DesignerDomains VALUES ({domain}, {owner}, 'Domain', '', '', '', '', 'Draft', 0);
                INSERT INTO DesignerProcessFlows VALUES ({owner}, {domain}, 'parent', 'Parent', NULL, NULL, 0);
                INSERT INTO DesignerProcessFlows VALUES ({owner}, {domain}, 'child', 'Child', 'parent', 0, 0);
                INSERT INTO ContentRevisions (RepositoryId, RevisionId, ReferenceJson, EvidenceSchemaVersion, ContentJson, DigestSha256,
                    RepositoryKey, Severity, ShortDescription, Title, ReportBytes)
                    VALUES ({repo}, 'revision', {"{}"}, 1, {"{}"}, {new string('0', 64)}, 'repo', 'Medium', 'Description', 'Title', X'61');
                INSERT INTO Flags (FlagId, OwnerReference, RaisedBy, RaisedUtc, RepositoryId, RevisionId, State)
                    VALUES ({flag}, {owner}, 'tester', 1, {repo}, 'revision', 'Raised');
                INSERT INTO FlagDisplayNumbers (FlagId) VALUES ({flag});
                """, cancellationToken);
        }

        if (upgrade)
        {
            await EpicDatabaseMigrator.ApplyAsync(database, cancellationToken);
        }
        DeleteWorkspace deletion = Subject(services);
        WorkspaceDeletionPreview preview = await deletion.PreviewAsync(workspace, canCheckout: false, cancellationToken);
        await Assert.That(preview.Counts["Repositories"]).IsEqualTo(1);
        await Assert.That(preview.Counts["DesignerProcessFlows"]).IsEqualTo(2);
        await Assert.That(preview.Counts["FlagDisplayNumbers"]).IsEqualTo(1);

        Guid operationId = preview.Receipt!.Value;
        if (failAtTable is not null)
        {
            string fault = $"""
                CREATE TRIGGER RefuseModulePurge BEFORE DELETE ON "{failAtTable}"
                BEGIN SELECT RAISE(ABORT, 'Test refused the module purge'); END;
                """;
            await db.Database.ExecuteSqlRawAsync(fault, cancellationToken);
            WorkspaceDeletionException error = (await Assert.That(() =>
                deletion.DeleteAsync(workspace, operationId, false, false, cancellationToken)).Throws<WorkspaceDeletionException>())!;
            await Assert.That(error.Failure).IsEqualTo(WorkspaceDeletionFailure.Restored);
            await Assert.That(deletion.Status(workspace, operationId, canCheckout: false).Committed).IsFalse();
            await Assert.That(registration.Catalog(cancellationToken).Select(item => item.Id)).IsEquivalentTo([workspace, survivor]);
        }
        else
        {
            WorkspaceDeletionStatus outcome = await deletion.DeleteAsync(workspace, operationId, retry: false,
                canCheckout: false, cancellationToken);

            await Assert.That(outcome.Committed && !outcome.CleanupPending).IsTrue();
            await Assert.That(registration.Catalog(cancellationToken).Select(item => item.Id)).IsEquivalentTo([survivor]);
            await Assert.That(() => registration.Launch(workspace, "Delete target", [], cancellationToken)).Throws<WorkspaceSetupException>();
        }

        await Assert.That(deletion.Pending(canCheckout: true)).IsEmpty();
        await Assert.That(registration.Launch(survivor, "Keep workspace", [], cancellationToken).Id).IsEqualTo(survivor);
        long retainedWorkspaces = failAtTable is null ? 1 : 2;
        foreach (string table in preview.Counts.Keys)
        {
            // The fixture creates the same owned graph in each workspace.
            string query = $"SELECT COUNT(*) AS Value FROM \"{table}\"";
            long count = await db.Database.SqlQueryRaw<long>(query).SingleAsync(cancellationToken);
            await Assert.That(count).IsEqualTo(preview.Counts[table] * retainedWorkspaces).Because(table);
        }
        await Assert.That(await db.Database.SqlQueryRaw<long>("SELECT COUNT(*) AS Value FROM ProviderConnections").SingleAsync(cancellationToken)).IsEqualTo(1);
        await Assert.That(await db.Database.SqlQueryRaw<long>("SELECT COUNT(*) AS Value FROM pragma_foreign_key_check").SingleAsync(cancellationToken)).IsEqualTo(0);
    }

    [Test]
    [EpicRequirement("workspace-deletion-concurrency")]
    public async Task Delete_RejectsStalePlansAndFencesChildWritesDuringStaging(CancellationToken cancellationToken)
    {
        using var fixture = new TemporaryDirectory();
        string database = await PrepareAsync(fixture, cancellationToken);
        await using ServiceProvider services = Services(database);
        IWorkspaceDeletionStore store = services.GetRequiredService<IWorkspaceDeletionStore>();
        DeleteWorkspace deletion = Subject(services);
        string workspace = Guid.NewGuid().ToString("D");
        var workspaceId = Guid.Parse(workspace);
        string domain = Guid.NewGuid().ToString("D");
        string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        db.InsertWorkspace(workspace, organization, "target", "Target");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO DesignerDomains VALUES ({domain}, {workspace}, 'Domain', '', '', '', '', 'Draft', 0);
            INSERT INTO Indexes VALUES ({workspace}, 'index', 'Index', 'Description');
            """, cancellationToken);
        WorkspaceDeletionPreview preview = await deletion.PreviewAsync(workspaceId, false, cancellationToken);
        await db.Database.ExecuteSqlAsync($"UPDATE Indexes SET Title = 'Changed' WHERE WorkspaceId = {workspace};", cancellationToken);
        await Assert.That(() => deletion.DeleteAsync(workspaceId, preview.Receipt!.Value, false, false, cancellationToken))
            .Throws<WorkspaceDeletionException>();

        WorkspaceDeletionSnapshot snapshot = store.Snapshot(workspaceId, includeImpact: false, cancellationToken)!;
        var journal = new WorkspaceDeletionJournal(workspaceId, Guid.NewGuid(), null, null, false, false, []);
        store.Begin(snapshot, journal, approvalExpires: null, cancellationToken);
        await Assert.That(() => db.Database.ExecuteSqlAsync($"""
            INSERT INTO DesignerConcepts (Id, DomainId, Name, Definition, Notes, ReviewStatus, Version, NameKey)
            VALUES ({Guid.NewGuid().ToString("D")}, {domain}, 'Concept', '', '', 'Draft', 0, 'CONCEPT');
            """, cancellationToken)).Throws<SqliteException>();
        deletion.Recover(error => throw error);
        await Assert.That(deletion.Pending(canCheckout: true)).IsEmpty();
        await Assert.That(store.Snapshot(workspaceId, includeImpact: false, cancellationToken)).IsNotNull();
        WorkspaceDeletionStatus restored = deletion.Status(workspaceId, journal.OperationId, canCheckout: false);
        await Assert.That(restored.Committed || restored.RecoveryPending).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [EpicRequirement("workspace-deletion-storage")]
    public async Task PreparedSchema_FencesEveryWorkspaceOwnedTable(bool upgrade, CancellationToken cancellationToken)
    {
        using var fixture = new TemporaryDirectory();
        string database = upgrade ? Path.Combine(fixture.Path, "previous.db") : await PrepareAsync(fixture, cancellationToken);
        if (upgrade)
        {
            await SchemaUpgradeFixture.PrepareAsync(database, SchemaUpgradeFixture.BeforeDeletionHardening, cancellationToken);
            await EpicDatabaseMigrator.ApplyAsync(database, cancellationToken);
        }
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        string[] owned = await db.Database.SqlQueryRaw<string>("""
            WITH RECURSIVE Owned(Name) AS (
                SELECT 'Workspaces'
                UNION
                SELECT t.name FROM sqlite_schema t JOIN pragma_foreign_key_list(t.name) k
                JOIN Owned parent ON k."table" = parent.Name WHERE t.type = 'table'
            )
            SELECT Name AS Value FROM Owned;
            """).ToArrayAsync(cancellationToken);
        string[] tables = await db.Database.SqlQueryRaw<string>(
            "SELECT name AS Value FROM sqlite_schema WHERE type = 'table'").ToArrayAsync(cancellationToken);
        await Assert.That(tables.Except(owned)).IsEquivalentTo([
            "ConfigurationSpecs", "ProviderConnections", "SettingsDocuments", "WorkspaceDeletionOperations",
            "__EFMigrationsHistory", "__EFMigrationsLock", "sqlite_sequence"]);
        string[] guards = await db.Database.SqlQueryRaw<string>("""
            SELECT name AS Value FROM sqlite_schema WHERE type = 'trigger' AND name GLOB 'GuardWorkspaceDeletion_*'
            """).ToArrayAsync(cancellationToken);
        string[] revisions = await db.Database.SqlQueryRaw<string>("""
            SELECT name AS Value FROM sqlite_schema WHERE type = 'trigger' AND name GLOB 'ReviseWorkspaceDeletion_*'
            """).ToArrayAsync(cancellationToken);
        string[] verbs = ["INSERT", "UPDATE", "DELETE"];
        await Assert.That(guards).IsEquivalentTo(owned.SelectMany(table => verbs.Select(verb => $"GuardWorkspaceDeletion_{table}_{verb}")));
        await Assert.That(revisions).IsEquivalentTo(owned.Where(table => table != "Workspaces")
            .SelectMany(table => verbs.Select(verb => $"ReviseWorkspaceDeletion_{table}_{verb}"))
            .Append("ReviseWorkspaceDeletion_Workspaces_UPDATE"));
    }

    [Test]
    [EpicRequirement("workspace-deletion-concurrency")]
    public async Task Confirm_BlocksForLiveWorkspaceActivity_ThenReusesThePreview(CancellationToken cancellationToken)
    {
        using var fixture = new TemporaryDirectory();
        string database = await PrepareAsync(fixture, cancellationToken);
        await using ServiceProvider services = Services(database);
        await using ServiceProvider other = Services(database);
        var registration = new WorkspaceRegistration(services.GetRequiredService<IWorkspaceRegistrationStorageService>(), new RepositoryFolderBrowser());
        Guid workspace = registration.Entry(create: true, cancellationToken).DraftId!.Value;
        registration.Launch(workspace, "Target", [], cancellationToken);
        Guid neighbor = registration.Entry(create: true, cancellationToken).DraftId!.Value;
        registration.Launch(neighbor, "Neighbor", [], cancellationToken);
        DeleteWorkspace deletion = Subject(services);

        WorkspaceDeletionPreview preview;
        IWorkspaceActivity activity = other.GetRequiredService<IWorkspaceActivity>();
        using (activity.Acquire(workspace))
        using (services.GetRequiredService<IWorkspaceActivity>().Acquire(workspace))
        {
            preview = await deletion.PreviewAsync(workspace, false, cancellationToken);
            WorkspaceDeletionException busy = (await Assert.That(() =>
                deletion.DeleteAsync(workspace, preview.Receipt!.Value, false, false, cancellationToken)).Throws<WorkspaceDeletionException>())!;
            await Assert.That(busy.Failure).IsEqualTo(WorkspaceDeletionFailure.Busy);
            using IDisposable neighborScope = activity.Acquire(neighbor, exclusive: true);
        }

        WorkspaceDeletionStatus removed = await deletion.DeleteAsync(workspace, preview.Receipt!.Value, false, false, cancellationToken);
        await Assert.That(removed.Committed).IsTrue();
        await Assert.That(registration.Catalog(cancellationToken).Select(entry => entry.Id)).IsEquivalentTo([neighbor]);
    }

    [Test]
    [Arguments("staging")]
    [Arguments("committed")]
    [Arguments("delete")]
    [Arguments("outside")]
    [Arguments("rollback")]
    [Arguments("pending")]
    [EpicRequirement("workspace-deletion-recovery")]
    public async Task ManagedCheckouts_FollowTheApprovedScopeAndCommitPhase(string phase, CancellationToken cancellationToken)
    {
        using var fixture = new TemporaryDirectory();
        using var origin = new GitCheckoutFixture();
        using var disk = new GitCheckoutFixture();
        await origin.CommitAsync("file.txt", "Committed baseline\r\n", cancellationToken);
        string database = await PrepareAsync(fixture, cancellationToken);
        await using ServiceProvider services = Services(database);
        IWorkspaceDeletionStore store = services.GetRequiredService<IWorkspaceDeletionStore>();
        var files = new WorkspaceCheckoutFiles();
        var layout = WorkspaceLayout.Create(Path.Combine(disk.Path, "workspace"));
        Directory.CreateDirectory(layout.Folder);
        const string checkoutName = "repo";
        string checkout = layout.MainCheckoutPath(checkoutName);
        Directory.CreateDirectory(checkout);
        await origin.GitAsync(["-C", checkout, "init", "--template=", "-b", "main"], cancellationToken);
        await origin.GitAsync(["-C", checkout, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.test",
            "-c", "commit.gpgsign=false", "commit", "--allow-empty", "-m", "Managed checkout"], cancellationToken);
        string work = Path.Combine(checkout, "local.txt");
        await File.WriteAllTextAsync(work, "Local work\r\n", cancellationToken);
        string workspace = Guid.NewGuid().ToString("D");
        var workspaceId = Guid.Parse(workspace);
        string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        string repository = Guid.NewGuid().ToString("D");
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        db.InsertWorkspace(workspace, organization, "target", "Target");
        await db.Database.ExecuteSqlAsync($"UPDATE Workspaces SET Folder = {layout.Folder} WHERE WorkspaceId = {workspace};", cancellationToken);
        db.InsertRepository(repository, organization, workspace, "Local");
        db.InsertCheckout(repository, workspace, organization, checkoutName, "REPO", null);

        if (phase == "rollback")
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER RefuseWorkspacePurge BEFORE DELETE ON Workspaces
                BEGIN SELECT RAISE(ABORT, 'Test refused the purge'); END;
                """, cancellationToken);
            DeleteWorkspace deletion = Subject(services);
            WorkspaceDeletionPreview preview = await deletion.PreviewAsync(workspaceId, canCheckout: true, cancellationToken);
            WorkspaceDeletionException error = (await Assert.That(() =>
                deletion.DeleteAsync(workspaceId, preview.Receipt!.Value, false, true, cancellationToken)).Throws<WorkspaceDeletionException>())!;
            await Assert.That(error.Failure).IsEqualTo(WorkspaceDeletionFailure.Restored);
            await Assert.That(await File.ReadAllTextAsync(work, cancellationToken)).IsEqualTo("Local work\r\n");
            await Assert.That(deletion.Pending(canCheckout: true)).IsEmpty();
            await Assert.That(store.Snapshot(workspaceId, includeImpact: false, cancellationToken)).IsNotNull();
            return;
        }

        if (phase is "delete" or "outside")
        {
            string worktree = phase == "outside" ? Path.Combine(disk.Path, "external") : layout.WorktreePath(checkoutName, "second");
            Directory.CreateDirectory(Path.GetDirectoryName(worktree)!);
            await origin.GitAsync(["-C", checkout, "worktree", "add", "-b", "second", worktree], cancellationToken);
            DeleteWorkspace deletion = Subject(services);
            WorkspaceDeletionPreview preview = await deletion.PreviewAsync(workspaceId, canCheckout: true, cancellationToken);
            if (phase == "outside")
            {
                await Assert.That(preview.Receipt).IsNull();
                await Assert.That(preview.Blocker).Contains("outside worktrees");
                await Assert.That(Directory.Exists(checkout) && Directory.Exists(worktree)).IsTrue();
                return;
            }

            await Assert.That(preview.LocalWork).IsNotEmpty();
            await Assert.That(preview.ManagedPaths).IsEquivalentTo([checkout, worktree]);
            WorkspaceDeletionStatus outcome = await deletion.DeleteAsync(workspaceId, preview.Receipt!.Value, false, true, cancellationToken);
            await Assert.That(outcome.Committed && !outcome.CleanupPending).IsTrue();
            await Assert.That(Directory.Exists(checkout) || Directory.Exists(worktree)).IsFalse();
            await Assert.That(Directory.Exists(origin.Path) && Directory.Exists(layout.Folder)).IsTrue();
            return;
        }

        bool committed = phase is "committed" or "pending";
        WorkspaceDeletionSnapshot snapshot = store.Snapshot(workspaceId, includeImpact: false, cancellationToken)!;
        var journal = new WorkspaceDeletionJournal(workspaceId, Guid.NewGuid(), layout.Folder, files.LayoutIdentity(layout), true, false, []);
        store.Begin(snapshot, journal, approvalExpires: null, cancellationToken);
        string? staged = null;
        await files.QuarantineAsync(layout, checkoutName, [], moves =>
        {
            staged = moves.Single().Aside;
            store.RetainMoves(journal with { Moves = [new(journal.OperationId, workspaceId, checkoutName, layout.Folder, moves)] });
            return Task.FromResult(true);
        });
        if (committed)
        {
            store.Purge(journal, cancellationToken);
        }

        await Assert.That(Directory.Exists(staged)).IsTrue();
        DeleteWorkspace restarted = Subject(services);
        if (phase == "pending")
        {
            string displaced = Path.Combine(disk.Path, "quarantined-checkout");
            Directory.Move(staged!, displaced);
            Directory.CreateDirectory(staged!);
            WorkspaceDeletionStatus blocked = await restarted.DeleteAsync(workspaceId, journal.OperationId, true, true, cancellationToken);
            await Assert.That(blocked.Committed && blocked.CleanupPending).IsTrue();
            await Assert.That(blocked.CleanupError).Contains("managed checkout repo");
            await Assert.That(Directory.Exists(staged) && Directory.Exists(displaced)).IsTrue();
            await Assert.That(restarted.Pending(canCheckout: false)).IsEmpty();
            var candidate = Guid.NewGuid();
            db.InsertWorkspace(candidate.ToString("D"), organization, "candidate", "Candidate");
            IWorkspaceFolderStorage folders = services.GetRequiredService<IWorkspaceFolderStorage>();
            await Assert.That(folders.Save(candidate, layout, cancellationToken)).IsEqualTo(WorkspaceFolderSaveOutcome.FolderUnavailable);

            Directory.Delete(staged!, recursive: false);
            Directory.Move(displaced, staged!);
            WorkspaceDeletionStatus completed = await restarted.DeleteAsync(workspaceId, journal.OperationId, true, true, cancellationToken);
            await Assert.That(completed.CleanupPending).IsFalse();
            await Assert.That(folders.Save(candidate, layout, cancellationToken)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        }
        else
        {
            restarted.Recover(error => throw error);
        }

        await Assert.That(restarted.Pending(canCheckout: true)).IsEmpty();
        await Assert.That(Directory.Exists(staged)).IsFalse();
        await Assert.That(Directory.Exists(checkout)).IsEqualTo(!committed);
        await Assert.That(store.Snapshot(workspaceId, includeImpact: false, cancellationToken) is not null).IsEqualTo(!committed);
        if (!committed)
        {
            await Assert.That(await File.ReadAllTextAsync(work, cancellationToken)).IsEqualTo("Local work\r\n");
        }
        await Assert.That(Directory.Exists(origin.Path)).IsTrue();
    }

    private static async Task<string> PrepareAsync(TemporaryDirectory fixture, CancellationToken cancellationToken)
    {
        string path = Path.Combine(fixture.Path, "epic.db");
        await TestDatabase.CreateAsync(path, cancellationToken);
        return path;
    }

    private static ServiceProvider Services(string path)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, WorkspaceAccess.Unrestricted);
        services.AddSingleton<IWorkspaceFolderFiles, WorkspaceFolderFiles>();
        services.AddWorkspaceDeletion(path, WorkspaceAccess.Unrestricted);
        return services.BuildServiceProvider();
    }

    private static DeleteWorkspace Subject(IServiceProvider services) =>
        new(services.GetRequiredService<IWorkspaceDeletionStore>(), new WorkspaceCheckoutFiles(), new GitWorktreeReader(), TimeProvider.System);
}
