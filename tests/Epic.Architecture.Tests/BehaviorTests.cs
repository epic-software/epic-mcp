using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Boundary", "Process")]
[Collection(PublishedPackagesCollection.Name)]
public sealed class BehaviorTests
{
    [Fact, Trait("Requirement", "authorization")]
    public async Task PostAction_DeniedPermission_ReturnsForbidden()
    {
        await using var server = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: new() { ["MCP_ALLOWED_ACTIONS"] = "reviews.read" });
        using var response = await server.ActionAsync("reviews.register", CompositionCases.ValidArguments("findings_register")["request"]!);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact, Trait("Requirement", "authorization")]
    public async Task CallToolAsync_DeniedPermission_ReturnsToolError()
    {
        await using var server = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: new() { ["MCP_ALLOWED_ACTIONS"] = "reviews.read" });
        var result = await server.Client.CallToolAsync("findings_register", CompositionCases.ValidArguments("findings_register"));
        Assert.True(result.IsError);
        Assert.NotEmpty(Assert.Single(result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>()).Text);
    }

    [Fact, Trait("Requirement", "authorization")]
    public async Task GetCapabilities_MissingBearerToken_ReturnsUnauthorized()
    {
        await using var server = await ServerProcess.StartAsync("");
        using var client = new HttpClient { BaseAddress = server.Http.BaseAddress };
        using var result = await client.GetAsync("/api/capabilities");
        Assert.Equal(HttpStatusCode.Unauthorized, result.StatusCode);
    }

    [Fact, Trait("Requirement", "authorization")]
    public async Task GetCapabilities_RestrictedPermissions_AdvertisesExactAuthorizedAction()
    {
        await using var server = await ServerProcess.StartAsync("reviews,workspace-catalog", extra: new() { ["MCP_ALLOWED_ACTIONS"] = "reviews.read" });
        var result = await server.Http.GetFromJsonAsync<JsonElement>("/api/capabilities");
        Assert.Equal(new[] { "reviews.read" }, result.GetProperty("actions").EnumerateArray().Select(value => value.GetString()));
    }

    [Theory, Trait("Requirement", "http-input")]
    [InlineData("null")]
    [InlineData("{\"operationKey\":\"old\",\"title\":\"Title\",\"description\":\"Old\"}")]
    [InlineData("{}")]
    public async Task PostAction_DeliberatelyInvalidInput_ReturnsBadRequest(string json)
    {
        await using var server = await ServerProcess.StartAsync("reviews,workspace-catalog");
        using var input = JsonDocument.Parse(json);
        using var result = await server.ActionAsync("reviews.register", input.RootElement);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
    }

    [Fact, Trait("Requirement", "http-input")]
    public async Task PostAction_ValidInput_UsesSelectedModuleSchema()
    {
        await using var server = await ServerProcess.StartAsync("reviews,workspace-catalog");
        using var response = await server.ActionAsync("reviews.register", CompositionCases.ValidArguments("findings_register")["request"]!);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "description", "id", "operationKey", "registeredAt", "title" },
            json.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    [Theory, Trait("Requirement", "module-removal")]
    [InlineData("/api/submissions/evaluate", true)]
    [InlineData("/ui/prompt/efficiency.js", false)]
    public async Task RetiredPromptEndpoints_ReturnNotFound(string path, bool post)
    {
        await using var server = await ServerProcess.StartAsync("reviews,index,workspace-catalog");
        using var response = post ? await server.Http.PostAsJsonAsync(path, new { text = "Unused" }) : await server.Http.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
