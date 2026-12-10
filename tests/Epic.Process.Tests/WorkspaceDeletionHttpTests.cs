using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Epic.Testing;

namespace Epic.Process.Tests;

[ParallelGroup("Published hosts")]
public sealed class WorkspaceDeletionHttpTests
{
    [Test]
    [EpicRequirement("workspace-deletion-http")]
    public async Task Loopback_RequiresAConfirmedScopedRequest_AndKeepsDeletionOffMcp(CancellationToken cancellationToken)
    {
        await using ServerProcess server = await ServerProcess.StartAsync("workspace", capabilities: ServerProcess.AppsClient, seedCatalog: true);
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
        JsonElement before = await server.Http.GetFromJsonAsync<JsonElement>("/api/workspaces", cancellationToken);
        await Assert.That(before.GetProperty("workspaces").GetArrayLength()).IsEqualTo(1);

        using HttpResponseMessage deleted = await HttpClientJsonExtensions.PostAsJsonAsync(server.Http, path, new { receipt }, cancellationToken);
        await Assert.That(deleted.StatusCode).IsEqualTo(HttpStatusCode.OK);
        JsonElement after = await server.Http.GetFromJsonAsync<JsonElement>("/api/workspaces", cancellationToken);
        await Assert.That(after.GetProperty("workspaces").GetArrayLength()).IsEqualTo(0);
        await Assert.That(after.GetProperty("pending").GetArrayLength()).IsEqualTo(0);
        using HttpResponseMessage repeated = await HttpClientJsonExtensions.PostAsJsonAsync(server.Http, path, new { receipt }, cancellationToken);
        await Assert.That(repeated.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(await server.Client.ListToolsAsync(cancellationToken: cancellationToken))
            .DoesNotContain(tool => tool.Name is "workspace_delete" or "workspace_deletion_preview");
    }

    [Test]
    [EpicRequirement("workspace-deletion-http")]
    public async Task Loopback_HidesAnExcludedWorkspaceAndEnforcesWritePermission(CancellationToken cancellationToken)
    {
        string path = "/api/workspaces/" + CatalogSeed.Workspace + "/deletion/preview";
        var environment = new Dictionary<string, string?> { ["MCP_ALLOWED_WORKSPACES"] = Guid.NewGuid().ToString("D") };
        await using ServerProcess restricted = await ServerProcess.StartAsync("workspace", extra: environment, seedCatalog: true);
        using HttpResponseMessage excluded = await HttpClientJsonExtensions.PostAsJsonAsync(restricted.Http, path, new { }, cancellationToken);
        await Assert.That(excluded.StatusCode).IsEqualTo(HttpStatusCode.NotFound);

        environment = new() { ["MCP_ALLOWED_ACTIONS"] = "workspace.read" };
        await using ServerProcess readOnly = await ServerProcess.StartAsync("workspace", extra: environment, seedCatalog: true);
        using HttpResponseMessage denied = await HttpClientJsonExtensions.PostAsJsonAsync(readOnly.Http, path, new { }, cancellationToken);
        await Assert.That(denied.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        JsonElement list = await readOnly.Http.GetFromJsonAsync<JsonElement>("/api/workspaces", cancellationToken);
        await Assert.That(list.GetProperty("canDelete").GetBoolean()).IsFalse();
    }
}
