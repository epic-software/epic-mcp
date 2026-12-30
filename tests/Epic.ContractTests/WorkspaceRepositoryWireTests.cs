using System.Text.Json;
using Epic.Infra.Git;
using Epic.Mcp;
using Epic.Modules.Workspace;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Exercises the repository tools over MCP with SQLite and real local Git, replacing only the hosted repository and remote transport.
/// </summary>
[Property("Requirement", "workspace-repository-checkout-tools")]
public sealed class WorkspaceRepositoryWireTests
{
    private static readonly string[] s_identity = ["-c", "user.name=Fixture", "-c", "user.email=fixture@example.com", "-c", "commit.gpgsign=false"];

    /// <summary>
    /// Validates each checkout tool's output schema and pins the same payloads the frontend parses.
    /// </summary>
    [Test]
    public async Task CheckoutTools_CloneAdoptSyncAndWriteWorktrees_ReturnTheirDeclaredPayloads(CancellationToken cancellationToken)
    {
        using var origin = new GitCheckoutFixture();
        await origin.CommitAsync("application.txt", "initial\n", s_identity, cancellationToken);
        using var workspaceDisk = new GitCheckoutFixture();
        var writer = new LocalCloneWriter(new Uri(origin.Path));
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true, cancellationToken: cancellationToken, overrides: services =>
        {
            var hosted = new HostedFixture();
            services.AddSingleton<IWorkspaceHostedRepositoryLookup>(hosted);
            services.AddSingleton<IWorkspaceHostedRepositoryDiscovery>(hosted);
            services.AddSingleton<IRepositoryCloneWriter>(writer);
            services.AddSingleton<IRepositoryDiffReader, GitRepositoryDiffReader>();
        });
        var layout = WorkspaceLayout.Create(workspaceDisk.Path);
        await Assert.That(wire.Services.GetRequiredService<IWorkspaceFolderStorage>().Save(WorkspaceWire.Workspace, layout, cancellationToken)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        await writer.CloneAsync(layout, "Api", HostedFixture.Address, Guid.NewGuid(), cancellationToken);
        wire.Services.GetRequiredService<IWorkspaceCheckoutStore>().Write(store =>
        {
            GitRepository repository = store.Find(WorkspaceWire.Workspace)!.Find(WorkspaceWire.Repository)!;
            repository.LinkRemote(new Uri(origin.Path));
            store.SaveRemotes(repository);
            return true;
        }, cancellationToken);
        await writer.CloneAsync(layout, "Local", HostedFixture.Address, Guid.NewGuid(), cancellationToken);
        // The extra remote distinguishes the second manually cloned folder from the one already assigned.
        await WriteOriginAsync(layout.MainCheckoutPath("Local"), "https://github.com/test/local", cancellationToken);
        WorkspaceProviderConnection connection = wire.Services.GetRequiredService<IWorkspaceProviderConnections>()
            .Register(WorkspaceWire.Workspace, "GitHub", new Uri("https://github.com/"), cancellationToken)!;

        var scope = new Dictionary<string, object?> { ["workspaceId"] = WorkspaceWire.Workspace };
        var registered = new Dictionary<string, object?>(scope) { ["repositoryId"] = WorkspaceWire.Repository };
        var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [layout.Folder] = "C:/epic/workspace",
            [connection.Id.ToString("D")] = "10000000-0000-0000-0000-000000000050",
            [$"{connection.Id:N}:42"] = "10000000000000000000000000000050:42"
        };
        IReadOnlyList<Tool> tools = await ToolSurface.ListAsync(new WorkspaceModule(NoDatabase.Path), cancellationToken: cancellationToken);
        var checkedTools = new HashSet<string>(StringComparer.Ordinal);
        int worktreeNumber = 0;

        async Task<JsonElement> Capture(string tool, Dictionary<string, object?> arguments, Func<JsonElement, string?>? key = null,
            string? scenario = "seeded")
        {
            CallToolResult result = await wire.CallAsync(tool, arguments, cancellationToken);
            Tool schema = tools.Single(candidate => candidate.Name == tool);
            await Assert.That(schema.Meta?["ui"]?["visibility"]?.AsArray().Any(item => item?.GetValue<string>() == "app")).IsTrue();
            await Assert.That(ToolSurface.ResultProblems(schema, result)).IsEmpty()
                .Because(WorkspaceWire.Text(result));
            checkedTools.Add(tool);
            JsonElement value = result.StructuredContent!.Value;
            if (key?.Invoke(value) is { } generated)
            {
                replacements[generated] = $"fixture-worktree-{++worktreeNumber}";
            }

            if (scenario is not null)
            {
                await WebPayload.MatchAsync(tool, scenario, result, cancellationToken, payload => WebPayload.Normalize(payload, replacements));
            }
            return value;
        }

        await Capture("workspace_repositories_list", scope);
        JsonElement candidates = await Capture("workspace_repository_candidates_list", scope);
        string? candidateKey = candidates.GetProperty("repositories")[0].GetProperty("sourceKey").GetString();
        await Capture("workspace_repositories_sync", scope);
        await Capture("workspace_repository_adoption_preview", registered);
        await Capture("workspace_repository_adopt", registered);
        JsonElement trees = await Capture("repository_worktrees_list", registered, value =>
        {
            JsonElement main = value.GetProperty("worktrees")[0];
            JsonElement committedAt = main.GetProperty("lastCommit");
            _ = committedAt.GetDateTimeOffset();
            // The fixture commit uses the host's local offset, which changes across CI runners.
            replacements[committedAt.GetString()!] = "2026-01-01T00:00:00+00:00";
            return main.GetProperty("id").GetString();
        });
        string mainId = trees.GetProperty("worktrees")[0].GetProperty("id").GetString()!;
        JsonElement newTree = await Capture("repository_worktree_create", new(registered) { ["newBranch"] = "topic", ["from"] = "HEAD" },
            value => value.GetProperty("id").GetString());
        string worktreeId = newTree.GetProperty("id").GetString()!;
        await Assert.That(worktreeId).IsNotEqualTo(mainId);
        CallToolResult changes = await wire.CallAsync("repository_changes_list", new(registered)
        {
            ["worktreeId"] = worktreeId,
            ["comparison"] = "workingTree"
        }, cancellationToken);
        await Assert.That(changes.IsError == true).IsFalse().Because(WorkspaceWire.Text(changes));
        CallToolResult refused = await wire.CallAsync("repository_worktree_remove", new(registered) { ["worktreeId"] = mainId }, cancellationToken);
        await Assert.That(refused.IsError).IsTrue();

        await Capture("repository_worktree_remove", new(registered) { ["worktreeId"] = worktreeId });
        CallToolResult stale = await wire.CallAsync("repository_commits_list", new(registered) { ["worktreeId"] = worktreeId }, cancellationToken);
        await Assert.That(WorkspaceWire.Text(stale)).Contains("Refresh the list.", StringComparison.Ordinal);

        string checkout = layout.MainCheckoutPath("Api");
        string outside = Path.Join(Path.GetDirectoryName(workspaceDisk.Path), "outside");
        await origin.GitAsync(["-C", checkout, "worktree", "add", "--detach", outside], cancellationToken);
        await origin.GitAsync(["-C", outside, .. s_identity, "commit", "--allow-empty", "-m", "Detached worktree commit"], cancellationToken);
        string detachedCommit = await origin.GitAsync(["-C", outside, "rev-parse", "HEAD"], cancellationToken);
        await origin.GitAsync(["-C", checkout, "tag", "keep-detached", detachedCommit], cancellationToken);
        string admin = await origin.GitAsync(["-C", outside, "rev-parse", "--absolute-git-dir"], cancellationToken);
        string marker = Path.Join(outside, ".git");
        string savedMarker = Path.Join(outside, ".git.saved");
        File.Move(marker, savedMarker);
        var journal = new GitWorktreeRemovalJournal(checkout);
        _ = journal.Stage(admin);
        JsonElement recovered = await Capture("workspace_repositories_sync", scope, scenario: null);
        await Assert.That(recovered.GetProperty("recoveredWorktreeRemovals")[0].GetString()).IsEqualTo("Api");
        JsonElement listed = await Capture("repository_worktrees_list", registered, scenario: null);
        JsonElement missing = listed.GetProperty("worktrees")[1];
        await Assert.That(missing.GetProperty("placement").GetString()).IsEqualTo("outside");
        await Assert.That(missing.GetProperty("missing").GetBoolean()).IsTrue();
        await Assert.That(missing.GetProperty("canForget").GetBoolean()).IsTrue();
        var forget = new Dictionary<string, object?>(registered) { ["worktreeId"] = missing.GetProperty("id").GetString(), ["forgetMissing"] = true };
        JsonElement preview = await Capture("repository_worktree_remove", forget, scenario: null);
        await Assert.That(preview.GetProperty("removed").GetBoolean()).IsFalse();
        await Assert.That(preview.GetProperty("localWork").GetArrayLength()).IsEqualTo(1);
        string protectedReceipt = preview.GetProperty("confirmation").GetString()!;
        forget["confirmation"] = protectedReceipt;

        await origin.GitAsync(["-C", checkout, "tag", "-d", "keep-detached"], cancellationToken);
        JsonElement endangered = await Capture("repository_worktree_remove", forget, scenario: null);
        await Assert.That(endangered.GetProperty("removed").GetBoolean()).IsFalse();
        await Assert.That(endangered.GetProperty("localWork")[0].GetString()).Contains(detachedCommit, StringComparison.Ordinal);
        string receipt = endangered.GetProperty("confirmation").GetString()!;
        await Assert.That(receipt).IsNotEqualTo(protectedReceipt);
        forget["confirmation"] = receipt;

        File.Move(savedMarker, marker);
        CallToolResult restored = await wire.CallAsync("repository_worktree_remove", forget, cancellationToken);
        await Assert.That(restored.IsError).IsTrue();
        File.Move(marker, savedMarker);
        await File.WriteAllTextAsync(Path.Join(admin, "MERGE_MSG"), "New worktree metadata\r\n", cancellationToken);
        JsonElement revised = await Capture("repository_worktree_remove", forget, scenario: null);
        await Assert.That(revised.GetProperty("removed").GetBoolean()).IsFalse();
        string revisedReceipt = revised.GetProperty("confirmation").GetString()!;
        await Assert.That(revisedReceipt).IsNotEqualTo(receipt);
        forget["confirmation"] = revisedReceipt;
        JsonElement forgotten = await Capture("repository_worktree_remove", forget, scenario: null);
        await Assert.That(forgotten.GetProperty("removed").GetBoolean()).IsTrue();
        await Assert.That(File.Exists(Path.Join(outside, "application.txt"))).IsTrue();
        JsonElement remaining = await Capture("repository_worktrees_list", registered, scenario: null);
        await Assert.That(remaining.GetProperty("worktrees").GetArrayLength()).IsEqualTo(1);

        JsonElement started = await Capture("workspace_repository_link", new(scope) { ["name"] = "Library", ["url"] = HostedFixture.Address.AbsoluteUri });
        await Assert.That(started.GetProperty("sourceKey").GetString()).IsEqualTo(candidateKey);
        await WaitForOperationAsync(wire, cancellationToken);
        Guid library = Assigned(wire, cancellationToken).Single(repository => repository.Assignment!.CheckoutName == "Library").Id;
        WorkspaceCheckoutFiles.RemoveTree(layout.MainCheckoutPath("Library"));
        await Capture("repository_clone", new(scope) { ["repositoryId"] = library });
        await WaitForOperationAsync(wire, cancellationToken);
        await Assert.That(Directory.Exists(layout.MainCheckoutPath("Library"))).IsTrue();
        await Assert.That(Assigned(wire, cancellationToken).Single(repository => repository.Assignment!.CheckoutName == "Library").Id)
            .IsEqualTo(library);

        await Capture("workspace_repository_link_abandon", new(scope) { ["name"] = "AlreadyClear" }, scenario: null);
        await Capture("workspace_repository_delete", registered);
        await Assert.That(Directory.Exists(layout.MainCheckoutPath("Api"))).IsFalse();
        await Assert.That(checkedTools.Order()).IsEquivalentTo(WorkspaceRepositoryTools.Names.Order(), CollectionOrdering.Matching);
    }

    /// <summary>
    /// A reused registration name preserves both copies and holds deletion while other checkout writes proceed.
    /// </summary>
    [Test]
    public async Task Sync_PendingWorktreeNameReused_ReportsTheJournalAndAllowsOtherCheckoutWrites(CancellationToken cancellationToken)
    {
        using var origin = new GitCheckoutFixture();
        await origin.CommitAsync("application.txt", "initial\r\n", s_identity, cancellationToken);
        using var workspaceDisk = new GitCheckoutFixture();
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true, cancellationToken: cancellationToken);
        var layout = WorkspaceLayout.Create(workspaceDisk.Path);
        await Assert.That(wire.Services.GetRequiredService<IWorkspaceFolderStorage>().Save(WorkspaceWire.Workspace, layout, cancellationToken))
            .IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        await new GitCheckoutWriter(new WorkspaceCheckoutFiles()).CloneAsync(layout, "Managed", new Uri(origin.Path), Guid.NewGuid(), cancellationToken);
        var scope = new Dictionary<string, object?> { ["workspaceId"] = WorkspaceWire.Workspace };
        await wire.CallAsync("workspace_repositories_sync", scope, cancellationToken);

        Guid repositoryId = Assigned(wire, cancellationToken).Single(repository => repository.Assignment!.CheckoutName == "Managed").Id;
        var registered = new Dictionary<string, object?>(scope) { ["repositoryId"] = repositoryId };
        string checkout = layout.MainCheckoutPath("Managed");
        string outside = Path.Join(Path.GetDirectoryName(workspaceDisk.Path), "outside");
        await origin.GitAsync(["-C", checkout, "worktree", "add", "--detach", outside], cancellationToken);
        string admin = await origin.GitAsync(["-C", outside, "rev-parse", "--absolute-git-dir"], cancellationToken);
        Directory.Move(outside, outside + "-offline");
        string pending = new GitWorktreeRemovalJournal(checkout).Stage(admin);
        await origin.GitAsync(["-C", checkout, "worktree", "add", "--detach", outside], cancellationToken);
        string replacement = await origin.GitAsync(["-C", outside, "rev-parse", "--absolute-git-dir"], cancellationToken);
        await Assert.That(replacement).IsEqualTo(admin);

        CallToolResult sync = await wire.CallAsync("workspace_repositories_sync", scope, cancellationToken);
        JsonElement result = sync.StructuredContent!.Value;
        await Assert.That(result.GetProperty("recoveredWorktreeRemovals").GetArrayLength()).IsEqualTo(0);
        await Assert.That(result.GetProperty("skipped").EnumerateArray().Any(entry =>
            entry.GetProperty("checkoutName").GetString() == "Managed"
            && entry.GetProperty("message").GetString()!.Contains(".git/epic-worktree-removal", StringComparison.Ordinal))).IsTrue();

        CallToolResult created = await wire.CallAsync("repository_worktree_create", new(registered)
        {
            ["newBranch"] = "during-recovery",
            ["from"] = "HEAD"
        }, cancellationToken);
        await Assert.That(created.IsError == true).IsFalse().Because(WorkspaceWire.Text(created));
        CallToolResult deletion = await wire.CallAsync("workspace_repository_delete", registered, cancellationToken);
        await Assert.That(deletion.IsError).IsTrue();
        await Assert.That(WorkspaceWire.Text(deletion)).Contains(".git/epic-worktree-removal", StringComparison.Ordinal);
        await Assert.That(File.Exists(Path.Join(pending, "HEAD"))).IsTrue();
        await Assert.That(File.Exists(Path.Join(admin, "HEAD"))).IsTrue();

        await origin.GitAsync(["-C", checkout, "worktree", "remove", outside], cancellationToken);
        CallToolResult recovered = await wire.CallAsync("workspace_repositories_sync", scope, cancellationToken);
        await Assert.That(recovered.StructuredContent!.Value.GetProperty("recoveredWorktreeRemovals")[0].GetString()).IsEqualTo("Managed");
        await Assert.That(Directory.Exists(pending)).IsFalse();
        await Assert.That(File.Exists(Path.Join(admin, "HEAD"))).IsTrue();
    }

    [Test]
    public async Task Delete_IgnoredContentChangesAfterConfirmation_RequiresAFreshReceipt(CancellationToken cancellationToken)
    {
        using var origin = new GitCheckoutFixture();
        await origin.CommitAsync("application.txt", "initial\n", s_identity, cancellationToken);
        using var workspaceDisk = new GitCheckoutFixture();
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true, cancellationToken: cancellationToken);
        var layout = WorkspaceLayout.Create(workspaceDisk.Path);
        await Assert.That(wire.Services.GetRequiredService<IWorkspaceFolderStorage>().Save(WorkspaceWire.Workspace, layout, cancellationToken)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        var writer = new GitCheckoutWriter(new WorkspaceCheckoutFiles());
        await writer.CloneAsync(layout, "Managed", new Uri(origin.Path), Guid.NewGuid(), cancellationToken);
        string managed = layout.MainCheckoutPath("Managed");
        string info = Directory.CreateDirectory(Path.Join(managed, ".git", "info")).FullName;
        await File.AppendAllTextAsync(Path.Join(info, "exclude"), "\nlocal.settings\n", cancellationToken);
        string ignored = Path.Join(managed, "local.settings");
        await File.WriteAllTextAsync(ignored, "first", cancellationToken);
        await wire.CallAsync("workspace_repositories_sync", new() { ["workspaceId"] = WorkspaceWire.Workspace }, cancellationToken);
        Guid repositoryId = Assigned(wire, cancellationToken).Single(repository => repository.Assignment!.CheckoutName == "Managed").Id;
        var scope = new Dictionary<string, object?> { ["workspaceId"] = WorkspaceWire.Workspace, ["repositoryId"] = repositoryId };

        CallToolResult preview = await wire.CallAsync("workspace_repository_delete", scope, cancellationToken);
        await Assert.That(preview.IsError == true).IsFalse().Because(WorkspaceWire.Text(preview));
        JsonElement risk = preview.StructuredContent!.Value;
        await Assert.That(risk.GetProperty("localWork")[0].GetString()).Contains("ignored local file");
        await Assert.That(risk.GetProperty("outsideWorktrees").GetArrayLength()).IsEqualTo(0);
        string receipt = risk.GetProperty("confirmation").GetString()!;
        await File.WriteAllTextAsync(ignored, "later", cancellationToken);

        CallToolResult stale = await wire.CallAsync("workspace_repository_delete", new(scope) { ["confirmation"] = receipt }, cancellationToken);
        JsonElement revised = stale.StructuredContent!.Value;
        await Assert.That(revised.GetProperty("deleted").GetBoolean()).IsFalse();
        await Assert.That(File.Exists(ignored)).IsTrue();
        string replacement = revised.GetProperty("confirmation").GetString()!;
        await Assert.That(replacement).IsNotEqualTo(receipt);
        CallToolResult removed = await wire.CallAsync("workspace_repository_delete", new(scope) { ["confirmation"] = replacement }, cancellationToken);
        await Assert.That(removed.StructuredContent!.Value.GetProperty("deleted").GetBoolean()).IsTrue();
        await Assert.That(Directory.Exists(managed)).IsFalse();
    }

    /// <summary>
    /// Requires both actions for linking and hides destructive tools from clients without app support.
    /// </summary>
    [Test]
    [Arguments("workspace.read,workspace.write")]
    [Arguments("workspace.read,workspace.checkout")]
    public async Task Link_OneRequiredActionMissing_IsRefusedBeforeProviderAccess(string actions, CancellationToken cancellationToken)
    {
        var authorization = new Epic.Mcp.Host.CapabilityAuthorization(actions);
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true, cancellationToken: cancellationToken, authorization: authorization);
        CallToolResult link = await wire.CallAsync("workspace_repository_link", new()
        {
            ["workspaceId"] = WorkspaceWire.Workspace,
            ["name"] = "New",
            ["url"] = HostedFixture.Address.AbsoluteUri
        }, cancellationToken);
        await Assert.That(link.IsError).IsTrue();
        await Assert.That(WorkspaceWire.Text(link)).Contains("not authorized", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Keeps repository deletion and worktree removal available only in the Epic app.
    /// </summary>
    [Test]
    public async Task ListTools_NoAppCapability_OmitsDestructiveRepositoryTools(CancellationToken cancellationToken)
    {
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(cancellationToken: cancellationToken);
        IList<ModelContextProtocol.Client.McpClientTool> tools = await wire.Client.ListToolsAsync(cancellationToken: cancellationToken);
        string[] names = [.. tools.Select(tool => tool.Name)];
        await Assert.That(names).Contains("repository_worktree_create");
        await Assert.That(names).DoesNotContain("repository_worktree_remove");
        await Assert.That(names).DoesNotContain("workspace_repository_delete");
    }

    /// <summary>
    /// Lets workspace writers release external registrations while protecting present managed checkout data.
    /// </summary>
    [Test]
    public async Task Delete_WithoutCheckoutPermission_ReleasesOnlyTheExternalAssignment(CancellationToken cancellationToken)
    {
        using var origin = new GitCheckoutFixture();
        using var workspaceDisk = new GitCheckoutFixture();
        await origin.CommitAsync("application.txt", "initial\n", s_identity, cancellationToken);
        var authorization = new Epic.Mcp.Host.CapabilityAuthorization("workspace.read,workspace.write");
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true, authorization: authorization, cancellationToken: cancellationToken);
        var layout = WorkspaceLayout.Create(workspaceDisk.Path);
        await Assert.That(wire.Services.GetRequiredService<IWorkspaceFolderStorage>().Save(WorkspaceWire.Workspace, layout, cancellationToken)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        var writer = new GitCheckoutWriter(new WorkspaceCheckoutFiles());
        await writer.CloneAsync(layout, "Managed", new Uri(origin.Path), Guid.NewGuid(), cancellationToken);
        await wire.CallAsync("workspace_repositories_sync", new() { ["workspaceId"] = WorkspaceWire.Workspace }, cancellationToken);
        Guid managed = Assigned(wire, cancellationToken).Single(repository => repository.Assignment!.CheckoutName == "Managed").Id;

        CallToolResult denied = await wire.CallAsync("workspace_repository_delete", new()
        {
            ["workspaceId"] = WorkspaceWire.Workspace,
            ["repositoryId"] = managed
        }, cancellationToken);
        CallToolResult released = await wire.CallAsync("workspace_repository_delete", new()
        {
            ["workspaceId"] = WorkspaceWire.Workspace,
            ["repositoryId"] = WorkspaceWire.Repository
        }, cancellationToken);

        await Assert.That(denied.IsError).IsTrue();
        await Assert.That(WorkspaceWire.Text(denied)).Contains("not authorized", StringComparison.OrdinalIgnoreCase);
        await Assert.That(released.StructuredContent!.Value.GetProperty("deleted").GetBoolean()).IsTrue();
        await Assert.That(Directory.Exists(layout.MainCheckoutPath("Managed"))).IsTrue();
        await Assert.That(Assigned(wire, cancellationToken).Select(repository => repository.Id)).IsEquivalentTo(new[] { managed });
    }

    /// <summary>
    /// An operator can release the reservation after moving the checkout to safety.
    /// </summary>
    [Test]
    public async Task AbandonLink_RequiresTheCheckoutToBeMovedAndLeavesItsFilesAlone(CancellationToken cancellationToken)
    {
        const string name = "Interrupted";
        using var disk = new TemporaryDirectory();
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(cancellationToken: cancellationToken);
        var layout = WorkspaceLayout.Create(disk.Path);
        IWorkspaceFolderStorage folders = wire.Services.GetRequiredService<IWorkspaceFolderStorage>();
        await Assert.That(folders.Save(WorkspaceWire.Workspace, layout, cancellationToken)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        string checkout = Directory.CreateDirectory(layout.MainCheckoutPath(name)).FullName;
        await File.WriteAllTextAsync(Path.Combine(checkout, "work.txt"), "keep\r\n", cancellationToken);
        IWorkspaceCheckoutStore store = wire.Services.GetRequiredService<IWorkspaceCheckoutStore>();
        WorkspaceProviderConnection connection = wire.Services.GetRequiredService<IWorkspaceProviderConnections>()
            .Register(WorkspaceWire.Workspace, "GitHub", new Uri("https://github.com/"), cancellationToken)!;
        store.Write(session =>
        {
            session.AddLink(new(Guid.NewGuid(), WorkspaceWire.Workspace, name, layout.Folder, Guid.NewGuid(), false, connection.Id,
                new("github", "https://github.com/fixture", "42"), HostedFixture.Address, "fixture/library", null, new("checkout", "git")));
            return true;
        }, cancellationToken);
        var scope = new Dictionary<string, object?> { ["workspaceId"] = WorkspaceWire.Workspace, ["name"] = name };

        CallToolResult refused = await wire.CallAsync("workspace_repository_link_abandon", scope, cancellationToken);
        await Assert.That(refused.IsError).IsTrue();
        await Assert.That(WorkspaceWire.Text(refused)).Contains("Move the checkout");
        await Assert.That(store.Read(reader => reader.Links(WorkspaceWire.Workspace), cancellationToken)).HasSingleItem();

        string kept = Path.Combine(disk.Path, "kept");
        Directory.Move(checkout, kept);
        CallToolResult cleared = await wire.CallAsync("workspace_repository_link_abandon", scope, cancellationToken);
        CallToolResult replay = await wire.CallAsync("workspace_repository_link_abandon", scope, cancellationToken);
        await Assert.That(cleared.StructuredContent!.Value.GetProperty("abandoned").GetBoolean()).IsTrue();
        await Assert.That(replay.StructuredContent!.Value.GetProperty("abandoned").GetBoolean()).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(kept, "work.txt"), cancellationToken)).IsEqualTo("keep\r\n");
        await Assert.That(folders.Save(WorkspaceWire.Workspace, null, cancellationToken)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
    }

    [Test]
    public async Task Adopt_NormalRegistration_VerifiesTheOriginalCheckoutAndKeepsItsRepositoryId(CancellationToken cancellationToken)
    {
        using var origin = new GitCheckoutFixture();
        using var external = new GitCheckoutFixture();
        using var disk = new GitCheckoutFixture();
        await origin.CommitAsync("application.txt", "managed\r\n", cancellationToken);
        await external.CommitAsync("local.txt", "external\r\n", cancellationToken);
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true, cancellationToken: cancellationToken);
        RegisteredWorkspace workspace = wire.Services.GetRequiredService<WorkspaceRegistration>().Launch(
            Guid.NewGuid(), "Registered", [new(external.Path, "Api", "API")], cancellationToken);
        Guid repositoryId = workspace.Repositories.Single().Id;
        var layout = WorkspaceLayout.Create(disk.Path);
        await Assert.That(wire.Services.GetRequiredService<IWorkspaceFolderStorage>().Save(workspace.Id, layout, cancellationToken))
            .IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        var writer = new GitCheckoutWriter(new WorkspaceCheckoutFiles());
        await writer.CloneAsync(layout, "Api", new Uri(origin.Path), Guid.NewGuid(), cancellationToken);
        await WriteOriginAsync(external.Path, "https://github.com/example/different.git", cancellationToken);
        var scope = new Dictionary<string, object?> { ["workspaceId"] = workspace.Id, ["repositoryId"] = repositoryId };

        CallToolResult mismatch = await wire.CallAsync("workspace_repository_adoption_preview", scope, cancellationToken);
        await Assert.That(mismatch.StructuredContent!.Value.GetProperty("eligible").GetBoolean()).IsFalse();
        await Assert.That(mismatch.StructuredContent.Value.GetProperty("reason").GetString()).Contains("different Git origins");
        await WriteOriginAsync(external.Path, new Uri(origin.Path).AbsoluteUri, cancellationToken);
        CallToolResult eligible = await wire.CallAsync("workspace_repository_adoption_preview", scope, cancellationToken);
        await Assert.That(eligible.StructuredContent!.Value.GetProperty("eligible").GetBoolean()).IsTrue();

        await WriteOriginAsync(external.Path, "https://github.com/example/changed.git", cancellationToken);
        CallToolResult stale = await wire.CallAsync("workspace_repository_adopt", scope, cancellationToken);
        await Assert.That(stale.IsError).IsTrue();
        await WriteOriginAsync(external.Path, new Uri(origin.Path).AbsoluteUri, cancellationToken);
        CallToolResult adopted = await wire.CallAsync("workspace_repository_adopt", scope, cancellationToken);
        await Assert.That(adopted.StructuredContent!.Value.GetProperty("adopted").GetBoolean()).IsTrue();
        IWorkspaceCheckoutStore store = wire.Services.GetRequiredService<IWorkspaceCheckoutStore>();
        GitRepository saved = store.Read(reader => reader.Find(workspace.Id)!.Repositories.Single(), cancellationToken);
        await Assert.That(saved.Id).IsEqualTo(repositoryId);
        await Assert.That(saved.Assignment!.Placement.IsManaged).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(external.Path, "local.txt"), cancellationToken)).IsEqualTo("external\r\n");
    }

    private static IReadOnlyList<GitRepository> Assigned(WorkspaceWire wire, CancellationToken cancellationToken) =>
        wire.Services.GetRequiredService<IWorkspaceCheckoutStore>()
            .Read(reader => reader.Find(WorkspaceWire.Workspace)!.Repositories, cancellationToken);

    private static async Task WaitForOperationAsync(WorkspaceWire wire, CancellationToken cancellationToken)
    {
        CheckoutOperations operations = wire.Services.GetRequiredService<CheckoutOperations>();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        while (operations.Snapshot(WorkspaceWire.Workspace, cancellationToken) is { Length: > 0 } pending)
        {
            await Assert.That(pending.Any(operation => operation.State == CheckoutOperationStatus.Failed)).IsFalse()
                .Because(string.Join(" ", pending.Select(operation => operation.Error)));
            await Task.Delay(TimeSpan.FromMilliseconds(20), deadline.Token);
        }
    }

    private static async Task WriteOriginAsync(string checkout, string address, CancellationToken cancellationToken)
    {
        GitCheckout repo = await GitDiffCommand.OpenAsync(checkout, cancellationToken);
        GitDiffResult result = await GitDiffCommand.RunAsync(repo, ["config", "remote.origin.url", address], 4096, null, cancellationToken);
        await Assert.That(result.ExitCode).IsEqualTo(0);
    }

    private sealed class LocalCloneWriter(Uri origin) : IRepositoryCloneWriter
    {
        private readonly GitCheckoutWriter _writer = new(new WorkspaceCheckoutFiles());

        /// <inheritdoc />
        public Task CloneAsync(WorkspaceLayout layout, string checkoutName, Uri cloneUrl, Guid operationId,
            CancellationToken cancellationToken, Action<Action>? publish = null) => _writer.CloneAsync(layout, checkoutName, origin, operationId, cancellationToken, publish);

    }

    private sealed class HostedFixture : IWorkspaceHostedRepositoryLookup, IWorkspaceHostedRepositoryDiscovery
    {
        internal static Uri Address { get; } = new("https://github.com/fixture/library.git");

        private static ResolvedHostedRepository Repository { get; } =
            new(new("github", "https://github.com/fixture", "42"), "fixture/library", "Library", Address);

        /// <inheritdoc />
        public HostedRepositoryAddress ParseAddress(Uri address) => new("GitHub", new Uri("https://github.com/"), Repository.Locator);

        /// <inheritdoc />
        public Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken) =>
            Task.FromResult<ResolvedHostedRepository[]>([Repository]);

        /// <inheritdoc />
        public Task<HostedRepositoryPage> ListPageAsync(WorkspaceProviderConnection connection, string? cursor, CancellationToken cancellationToken) =>
            Task.FromResult(new HostedRepositoryPage([Repository], NextCursor: null));

        /// <inheritdoc />
        public Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken) =>
            Task.FromResult(Repository);

        /// <inheritdoc />
        public Task<ResolvedHostedRepository> ResolveByIdAsync(WorkspaceProviderConnection connection, string nativeRepositoryId,
            CancellationToken cancellationToken) => Task.FromResult(Repository);

    }
}
