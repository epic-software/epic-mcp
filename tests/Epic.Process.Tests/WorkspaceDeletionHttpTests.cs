using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Epic.Database.Maintenance;
using Epic.Database.Migrations;
using Epic.Infra.Git;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Process.Tests;

[ParallelGroup("Published hosts")]
public sealed class WorkspaceDeletionHttpTests
{
    [Test]
    [EpicRequirement("workspace-deletion-http")]
    public async Task Loopback_RequiresAConfirmedScopedRequest_AndKeepsDeletionOffMcp(CancellationToken cancellationToken)
    {
        string database = Path.Combine(PreparedPackages.WorkRoot, $"deletion-http-{Guid.NewGuid():N}.db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = database };
        await using ServerProcess server = await ServerProcess.StartAsync("workspace", extra: environment,
            capabilities: ServerProcess.AppsClient, seedCatalog: true);
        string path = "/api/workspaces/" + CatalogSeed.Workspace + "/deletion";
        using var anonymous = new HttpClient { BaseAddress = server.Http.BaseAddress };
        using HttpResponseMessage unauthorized = await anonymous.GetAsync("/api/workspaces", cancellationToken);
        await Assert.That(unauthorized.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        using var foreign = new HttpRequestMessage(HttpMethod.Post, path + "/preview");
        foreign.Headers.Add("Origin", "http://example.test");
        using HttpResponseMessage forbidden = await server.Http.SendAsync(foreign, cancellationToken);
        await Assert.That(forbidden.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);

        using HttpResponseMessage unconfirmed = await HttpClientJsonExtensions.PostAsJsonAsync(server.Http, path, new { receipt = Guid.NewGuid() }, cancellationToken);
        await Assert.That(unconfirmed.StatusCode).IsEqualTo(HttpStatusCode.Conflict);

        using HttpResponseMessage preview = await HttpClientJsonExtensions.PostAsJsonAsync(server.Http, path + "/preview", new { }, cancellationToken);
        preview.EnsureSuccessStatusCode();
        JsonElement plan = await preview.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        Guid receipt = plan.GetProperty("receipt").GetGuid();
        using HttpResponseMessage secondPreview = await HttpClientJsonExtensions.PostAsJsonAsync(server.Http, path + "/preview", new { }, cancellationToken);
        secondPreview.EnsureSuccessStatusCode();
        JsonElement secondPlan = await secondPreview.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        await Assert.That(secondPlan.GetProperty("receipt").GetGuid()).IsNotEqualTo(receipt);
        JsonElement before = await server.Http.GetFromJsonAsync<JsonElement>("/api/workspaces", cancellationToken);
        await Assert.That(before.GetProperty("workspaces").GetArrayLength()).IsEqualTo(1);

        string locks = database + ".workspace-activity";
        Directory.CreateDirectory(locks);
        using (FileStream activity = File.Open(Path.Combine(locks, CatalogSeed.Workspace.ToString("N")),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            using HttpResponseMessage busy = await HttpClientJsonExtensions.PostAsJsonAsync(server.Http, path, new { receipt }, cancellationToken);
            await Assert.That(busy.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
            JsonElement failure = await busy.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            await Assert.That(failure.GetProperty("code").GetString()).IsEqualTo("workspace-deletion-busy");
        }

        using HttpResponseMessage deleted = await HttpClientJsonExtensions.PostAsJsonAsync(server.Http, path, new { receipt }, cancellationToken);
        await Assert.That(deleted.StatusCode).IsEqualTo(HttpStatusCode.OK);
        JsonElement after = await server.Http.GetFromJsonAsync<JsonElement>("/api/workspaces", cancellationToken);
        await Assert.That(after.GetProperty("workspaces").GetArrayLength()).IsEqualTo(0);
        await Assert.That(after.GetProperty("pending").GetArrayLength()).IsEqualTo(0);
        using HttpResponseMessage repeated = await HttpClientJsonExtensions.PostAsJsonAsync(server.Http, path, new { receipt }, cancellationToken);
        await Assert.That(repeated.StatusCode).IsEqualTo(HttpStatusCode.OK);
        JsonElement status = await server.Http.GetFromJsonAsync<JsonElement>(path + "/" + receipt, cancellationToken);
        await Assert.That(status.GetProperty("operationId").GetGuid()).IsEqualTo(receipt);
        await Assert.That(status.GetProperty("committed").GetBoolean()).IsTrue();
        await Assert.That(await server.Client.ListToolsAsync(cancellationToken: cancellationToken))
            .DoesNotContain(tool => tool.Name is "workspace_delete" or "workspace_deletion_preview");
    }

    [Test]
    [EpicRequirement("workspace-deletion-http")]
    public async Task Loopback_DoesNotAdmitDeletionWhenTheActivityDirectoryIsUnavailable(CancellationToken cancellationToken)
    {
        string database = Path.Combine(PreparedPackages.WorkRoot, $"deletion-lock-{Guid.NewGuid():N}.db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = database };
        await using ServerProcess server = await ServerProcess.StartAsync("workspace", extra: environment,
            capabilities: ServerProcess.AppsClient, seedCatalog: true);
        string path = "/api/workspaces/" + CatalogSeed.Workspace + "/deletion";
        using HttpResponseMessage preview = await HttpClientJsonExtensions.PostAsJsonAsync(server.Http, path + "/preview", new { }, cancellationToken);
        preview.EnsureSuccessStatusCode();
        Guid receipt = (await preview.Content.ReadFromJsonAsync<JsonElement>(cancellationToken)).GetProperty("receipt").GetGuid();

        await File.WriteAllTextAsync(database + ".workspace-activity", "", cancellationToken);
        using HttpResponseMessage unavailable = await HttpClientJsonExtensions.PostAsJsonAsync(server.Http, path, new { receipt }, cancellationToken);
        await Assert.That(unavailable.StatusCode).IsEqualTo(HttpStatusCode.ServiceUnavailable);
        using HttpResponseMessage missing = await server.Http.GetAsync(path + "/" + receipt, cancellationToken);
        await Assert.That(missing.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        JsonElement catalog = await server.Http.GetFromJsonAsync<JsonElement>("/api/workspaces", cancellationToken);
        await Assert.That(catalog.GetProperty("workspaces").GetArrayLength()).IsEqualTo(1);
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(true, false, false)]
    [Arguments(true, true, false)]
    [Arguments(true, true, true)]
    [EpicRequirement("workspace-deletion-http")]
    public async Task PublishedHost_ReconcilesTheRetainedMoveOnStartup(bool staged, bool committed, bool retry, CancellationToken cancellationToken)
    {
        string database = Path.Combine(PreparedPackages.WorkRoot, $"deletion-restart-{Guid.NewGuid():N}.db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = database };
        await TestDatabase.CreateAsync(database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(database, cancellationToken: cancellationToken);
        var layout = WorkspaceLayout.Create(Path.Combine(PreparedPackages.WorkRoot, $"workspace-{Guid.NewGuid():N}"));
        const string checkoutName = "repo";
        string checkout = layout.MainCheckoutPath(checkoutName);
        Directory.CreateDirectory(Path.Combine(checkout, ".git"));
        string localFile = Path.Combine(checkout, "local.txt");
        await File.WriteAllTextAsync(localFile, "Uncommitted work\r\n", cancellationToken);
        await using (EpicDbContext db = EpicDbContextFactory.Create(database))
        {
            await db.Database.ExecuteSqlAsync($"UPDATE Workspaces SET Folder = {layout.Folder} WHERE WorkspaceId = {CatalogSeed.Workspace.ToString("D")};",
                cancellationToken);
        }

        var registrations = new ServiceCollection();
        registrations.AddWorkspaceDeletion(database, WorkspaceAccess.Unrestricted);
        await using ServiceProvider services = registrations.BuildServiceProvider();
        IWorkspaceDeletionStore store = services.GetRequiredService<IWorkspaceDeletionStore>();
        var files = new WorkspaceCheckoutFiles();
        var operation = new WorkspaceDeletionJournal(CatalogSeed.Workspace, Guid.NewGuid(), layout.Folder, files.LayoutIdentity(layout),
            RequiresCheckout: true, Committed: false, Moves: []);
        string? quarantine = null;
        using (store.Acquire(operation.WorkspaceId))
        {
            store.Begin(store.Snapshot(operation.WorkspaceId, includeImpact: false, cancellationToken)!,
                operation, approvalExpires: null, cancellationToken);
            await files.QuarantineAsync(layout, checkoutName, [], moves =>
            {
                quarantine = moves.Single().Aside;
                store.RetainMoves(operation with { Moves = [new(operation.OperationId, operation.WorkspaceId, checkoutName, layout.Folder, moves)] });
                return Task.FromResult(staged);
            });
            if (committed)
            {
                store.Purge(operation, cancellationToken);
            }
        }

        await Assert.That(Directory.Exists(quarantine)).IsEqualTo(staged);
        string? held = null;
        if (retry)
        {
            held = quarantine + "-held";
            Directory.Move(quarantine!, held);
            Directory.CreateDirectory(quarantine!);
        }

        await using ServerProcess server = await ServerProcess.StartAsync("workspace", extra: environment);
        string path = $"/api/workspaces/{operation.WorkspaceId}/deletion";
        if (held is not null)
        {
            using HttpResponseMessage pending = await HttpClientJsonExtensions.PostAsJsonAsync(server.Http, path,
                new { operationId = operation.OperationId }, cancellationToken);
            await Assert.That(pending.StatusCode).IsEqualTo(HttpStatusCode.Accepted);
            JsonElement pendingStatus = await pending.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            await Assert.That(pendingStatus.GetProperty("cleanupPending").GetBoolean()).IsTrue();

            Directory.Move(quarantine!, quarantine + "-replacement");
            Directory.Move(held, quarantine!);
            using HttpResponseMessage completed = await HttpClientJsonExtensions.PostAsJsonAsync(server.Http, path,
                new { operationId = operation.OperationId }, cancellationToken);
            await Assert.That(completed.StatusCode).IsEqualTo(HttpStatusCode.OK);
        }

        using HttpResponseMessage response = await server.Http.GetAsync(path + "/" + operation.OperationId, cancellationToken);
        response.EnsureSuccessStatusCode();
        JsonElement status = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        await Assert.That(status.GetProperty("committed").GetBoolean()).IsEqualTo(committed);
        await Assert.That(Directory.Exists(quarantine)).IsFalse();
        await Assert.That(Directory.Exists(checkout)).IsEqualTo(!committed);
        if (!committed)
        {
            await Assert.That(await File.ReadAllTextAsync(localFile, cancellationToken)).IsEqualTo("Uncommitted work\r\n");
        }
    }

    [Test]
    [EpicRequirement("workspace-deletion-http")]
    public async Task Loopback_HidesAnExcludedWorkspaceAndEnforcesDeletePermission(CancellationToken cancellationToken)
    {
        string path = "/api/workspaces/" + CatalogSeed.Workspace + "/deletion/preview";
        var environment = new Dictionary<string, string?> { ["MCP_ALLOWED_WORKSPACES"] = Guid.NewGuid().ToString("D") };
        await using ServerProcess restricted = await ServerProcess.StartAsync("workspace", extra: environment, seedCatalog: true);
        using HttpResponseMessage excluded = await HttpClientJsonExtensions.PostAsJsonAsync(restricted.Http, path, new { }, cancellationToken);
        await Assert.That(excluded.StatusCode).IsEqualTo(HttpStatusCode.NotFound);

        environment = new() { ["MCP_ALLOWED_ACTIONS"] = "workspace.read,workspace.write,workspace.checkout" };
        await using ServerProcess readOnly = await ServerProcess.StartAsync("workspace", extra: environment, seedCatalog: true);
        using HttpResponseMessage denied = await HttpClientJsonExtensions.PostAsJsonAsync(readOnly.Http, path, new { }, cancellationToken);
        await Assert.That(denied.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        JsonElement list = await readOnly.Http.GetFromJsonAsync<JsonElement>("/api/workspaces", cancellationToken);
        await Assert.That(list.GetProperty("canDelete").GetBoolean()).IsFalse();

        environment = new() { ["MCP_ALLOWED_ACTIONS"] = "workspace.read,workspace.delete" };
        await using ServerProcess permitted = await ServerProcess.StartAsync("workspace", extra: environment, seedCatalog: true);
        using HttpResponseMessage accepted = await HttpClientJsonExtensions.PostAsJsonAsync(permitted.Http, path, new { }, cancellationToken);
        await Assert.That(accepted.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }
}
