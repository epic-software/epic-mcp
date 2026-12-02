using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Epic.Testing;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Process.Tests;

[Trait("Boundary", "Process")]
[Collection(PreparedPackagesCollection.Name)]
public sealed class BehaviorTests
{
    [Fact, Trait("Requirement", "authorization")]
    public async Task PostAction_DeniedPermission_ReturnsForbidden()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: new() { ["MCP_ALLOWED_ACTIONS"] = "reviews.read" });
        using HttpResponseMessage response = await server.ActionAsync("reviews.register", CompositionCases.ValidArguments("findings_register")["request"]!);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact, Trait("Requirement", "authorization")]
    public async Task PostAction_DenyAllPolicy_ForbidsEveryActionAndLogsThePolicy()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: new() { ["MCP_ALLOWED_ACTIONS"] = "none" });
        JsonElement capabilities = await server.Http.GetFromJsonAsync<JsonElement>("/api/capabilities");
        Assert.Empty(capabilities.GetProperty("actions").EnumerateArray());
        using HttpResponseMessage response = await server.ActionAsync("reviews.register", CompositionCases.ValidArguments("findings_register")["request"]!);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        CallToolResult tool = await server.Client.CallToolAsync("workspace_catalog");
        Assert.True(tool.IsError);
        Assert.Contains(server.Errors, line => line.Contains("no action is permitted", StringComparison.Ordinal));
    }

    [Fact, Trait("Requirement", "authorization")]
    public async Task CallToolAsync_DeniedPermission_ReturnsToolError()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: new() { ["MCP_ALLOWED_ACTIONS"] = "reviews.read" });
        CallToolResult result = await server.Client.CallToolAsync("findings_register", CompositionCases.ValidArguments("findings_register"));
        Assert.True(result.IsError);
        Assert.Contains("not authorized", Assert.Single(result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>()).Text, StringComparison.Ordinal);
    }

    [Fact, Trait("Requirement", "authorization")]
    public async Task GetCapabilities_MissingBearerToken_ReturnsUnauthorized()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("");
        using var client = new HttpClient { BaseAddress = server.Http.BaseAddress };
        using HttpResponseMessage result = await client.GetAsync("/api/capabilities");
        Assert.Equal(HttpStatusCode.Unauthorized, result.StatusCode);
    }

    [Fact, Trait("Requirement", "authorization")]
    public async Task GetCapabilities_RestrictedPermissions_AdvertisesExactAuthorizedAction()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: new() { ["MCP_ALLOWED_ACTIONS"] = "reviews.read" });
        JsonElement result = await server.Http.GetFromJsonAsync<JsonElement>("/api/capabilities");
        Assert.Equal(new[] { "reviews.read" }, result.GetProperty("actions").EnumerateArray().Select(value => value.GetString()));
    }

    [Theory, Trait("Requirement", "http-input")]
    [InlineData("null")]
    [InlineData("{\"operationKey\":\"old\",\"title\":\"Title\",\"description\":\"Old\"}")]
    [InlineData("{}")]
    public async Task PostAction_DeliberatelyInvalidInput_ReturnsBadRequest(string json)
    {
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog");
        using var input = JsonDocument.Parse(json);
        using HttpResponseMessage result = await server.ActionAsync("reviews.register", input.RootElement);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
    }

    [Fact, Trait("Requirement", "http-input")]
    public async Task PostAction_ValidInput_UsesSelectedModuleSchema()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog", seedCatalog: true);
        using HttpResponseMessage response = await server.ActionAsync("reviews.register", CompositionCases.ValidArguments("findings_register")["request"]!);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "description", "id", "operationKey", "registeredAt", "title" },
            json.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    [Theory, Trait("Requirement", "module-removal")]
    [InlineData("/api/submissions/evaluate", true)]
    [InlineData("/ui/prompt/efficiency.js", false)]
    public async Task RetiredPromptEndpoints_ReturnNotFound(string path, bool post)
    {
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,index,workspace-catalog");
        using HttpResponseMessage response = post ? await server.Http.PostAsJsonAsync(path, new { text = "Unused" }) : await server.Http.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
