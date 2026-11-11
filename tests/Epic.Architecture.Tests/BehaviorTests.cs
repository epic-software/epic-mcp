using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Boundary", "Process")]
[Collection(PublishedPackagesCollection.Name)]
public sealed class BehaviorTests
{
    [Theory, Trait("Requirement", "authorization")]
    [InlineData("prompt.evaluate")]
    public async Task PostAction_DeniedPermission_ReturnsForbidden(string action)
    {
        await using var server = await ServerProcess.StartAsync("prompt-assistance", extra: new() { ["MCP_ALLOWED_ACTIONS"] = "prompt.metrics.read" });

        using var response = await server.ActionAsync(action, new { prompt = "Verify this request and return output." });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact, Trait("Requirement", "authorization")]
    public async Task CallToolAsync_DeniedPermission_ReturnsToolError()
    {
        await using var server = await ServerProcess.StartAsync("prompt-assistance", extra: new() { ["MCP_ALLOWED_ACTIONS"] = "prompt.metrics.read" });

        var result = await server.Client.CallToolAsync("prompt_evaluate", CompositionCases.ValidArguments("prompt_evaluate"));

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
        await using var server = await ServerProcess.StartAsync("prompt-assistance", extra: new() { ["MCP_ALLOWED_ACTIONS"] = "prompt.metrics.read" });

        var result = await server.Http.GetFromJsonAsync<JsonElement>("/api/capabilities");

        Assert.Equal(new[] { "prompt.metrics.read" }, result.GetProperty("actions").EnumerateArray().Select(value => value.GetString()));
    }

    [Theory, Trait("Requirement", "http-input")]
    [InlineData("analysis.analyze", "null")] [InlineData("findings.register", "null")] [InlineData("prompt.evaluate", "null")]
    [InlineData("findings.register", """{"operationKey":"old","title":"Title","description":"Old"}""")]
    [InlineData("analysis.analyze", "{}")] [InlineData("findings.register", "{}")] [InlineData("prompt.evaluate", "{}")]
    public async Task PostAction_DeliberatelyInvalidInput_ReturnsBadRequest(string action, string json)
    {
        await using var server = await ServerProcess.StartAsync("analysis,findings,prompt-assistance");
        using var input = JsonDocument.Parse(json);

        using var result = await server.ActionAsync(action, input.RootElement);

        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
    }


    [Theory, Trait("Requirement", "http-input")]
    [InlineData("analysis.analyze", "analysis_analyze_code", new[] { "id", "issues" })]
    [InlineData("findings.register", "findings_register", new[] { "description", "id", "operationKey", "registeredAt", "title" })]
    [InlineData("prompt.evaluate", "prompt_evaluate", new[] { "diagnostics", "score" })]
    public async Task PostAction_ValidInput_UsesSelectedModuleSchema(string action, string tool, string[] fields)
    {
        await using var server = await ServerProcess.StartAsync("analysis,findings,prompt-assistance");
        var input = CompositionCases.ValidArguments(tool)["request"]!;

        using var response = await server.ActionAsync(action, input);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(fields, json.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    [Theory, Trait("Requirement", "optional-evaluation")]
    [InlineData("", true)] [InlineData("prompt-assistance", false)]
    public async Task PostSubmission_ModuleSelection_ControlsOptionalEvaluation(string selection, bool absent)
    {
        await using var server = await ServerProcess.StartAsync(selection);

        using var response = await server.Http.PostAsJsonAsync("/api/submissions/evaluate", new { prompt = "Verify this defined behavior with sufficient context and return the output." });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(absent ? JsonValueKind.Null : JsonValueKind.Object, result.GetProperty("evaluation").ValueKind);
    }
}
