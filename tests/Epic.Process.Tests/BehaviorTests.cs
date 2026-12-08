using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Epic.Mcp;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

/// <summary>
/// Checks authentication and the finding action contract against one published loopback host.
/// </summary>
[Property("Boundary", "Process")]
[ParallelGroup("Application")]
[ClassDataSource<ApplicationHost>(Shared = SharedType.PerTestSession)]
public sealed class BehaviorTests(ApplicationHost host)
{
    private HttpClient Sut => host.Server.Http;

    [Test, Property("Requirement", "authorization")]
    public async Task GetCapabilities_MissingBearerToken_ReturnsUnauthorized(CancellationToken cancellationToken)
    {
        // Arrange
        using var anonymous = new HttpClient { BaseAddress = Sut.BaseAddress };

        // Act
        using HttpResponseMessage response = await anonymous.GetAsync("/api/capabilities", cancellationToken);

        // Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// Reports the same typed validation code and write outcome that MCP uses for a rejected registration.
    /// </summary>
    [Test, Property("Requirement", "http-input")]
    public async Task RegisterFinding_MissingRepository_ReturnsBadRequest(CancellationToken cancellationToken)
    {
        // Arrange
        var request = new { title = "Missing the repository" };

        // Act
        using HttpResponseMessage response = await HttpClientJsonExtensions.PostAsJsonAsync(Sut, "/api/actions/reviews.register", request, cancellationToken);

        // Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        JsonElement failure = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        await Assert.That(failure.GetProperty("code").GetString()).IsEqualTo("MOD103");
        await Assert.That(failure.GetProperty("failure").GetString()).IsEqualTo("Validation");
        await Assert.That(failure.GetProperty("writeOutcome").GetString()).IsEqualTo("Rejected");
    }

    [Test, Property("Requirement", "http-input")]
    public async Task RegisterFinding_ValidRequest_ReturnsTheCommittedFinding(CancellationToken cancellationToken)
    {
        // Arrange
        object request = CompositionCases.ValidArguments("reviews_finding_register")["request"]!;

        // Act
        using HttpResponseMessage response = await HttpClientJsonExtensions.PostAsJsonAsync(Sut, "/api/actions/reviews.register", request, cancellationToken);

        // Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        JsonElement receipt = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        await Assert.That(receipt.GetProperty("operationKey").GetString()).IsEqualTo("operation-29");
        await Assert.That(receipt.GetProperty("id").GetString()).IsNotNullOrEmpty();
    }

    /// <summary>
    /// A valid ID with no visible Finding yields the same failure and no write outcome over either transport.
    /// </summary>
    [Test, Property("Requirement", "failure-contract")]
    public async Task ReadFinding_MissingId_ReturnsTheSameClassifiedFailureOverHttpAndMcp(CancellationToken cancellationToken)
    {
        const string id = "missing-finding";
        using HttpResponseMessage response = await HttpClientJsonExtensions.PostAsJsonAsync(Sut, "/api/actions/reviews.read", new { id }, cancellationToken);
        JsonElement httpFailure = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        CallToolResult mcp = await host.Server.Client.CallToolAsync("reviews_finding_get",
            new Dictionary<string, object?> { ["id"] = id }, cancellationToken: cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(httpFailure.GetProperty("code").GetString()).IsEqualTo("MOD104");
        await Assert.That(httpFailure.GetProperty("failure").GetString()).IsEqualTo("NotFound");
        await Assert.That(httpFailure.GetProperty("writeOutcome").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(mcp.IsError).IsTrue();
        var mcpFailure = JsonElement.Parse(mcp.Meta!["epic/failure"]!.ToJsonString());
        await Assert.That(JsonElement.DeepEquals(httpFailure, mcpFailure)).IsTrue();
        await Assert.That(mcp.Meta.ContainsKey("epic/writeOutcome")).IsFalse();
    }

    /// <summary>
    /// Malformed settings identities fail admission, and absent well-formed identities still report not found.
    /// </summary>
    [Test, Property("Requirement", "owner-settings-storage")]
    [Arguments(null, ModuleErrorCodes.Validation, "Supply a settings page ID.")]
    [Arguments(" ", ModuleErrorCodes.Validation, "Supply a settings page ID.")]
    [Arguments("unregistered.page", ModuleErrorCodes.NotFound, "Settings page is unavailable.")]
    public async Task Settings_RejectsMissingOrUnknownPageId(string? pageId, string code, string message, CancellationToken cancellationToken)
    {
        var arguments = new Dictionary<string, object?> { ["pageId"] = pageId };
        CallToolResult read = await host.Server.Client.CallToolAsync("settings_page_get", arguments, cancellationToken: cancellationToken);
        arguments["values"] = new { };
        CallToolResult write = await host.Server.Client.CallToolAsync("settings_page_save", arguments, cancellationToken: cancellationToken);

        await Assert.That(read.IsError).IsTrue();
        await Assert.That(write.IsError).IsTrue();
        await Assert.That(read.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(code);
        await Assert.That(write.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(code);
        await Assert.That(read.Meta?[ToolResults.FailureKey]?["message"]?.GetValue<string>()).IsEqualTo(message);
        await Assert.That(write.Meta?[ToolResults.FailureKey]?["message"]?.GetValue<string>()).IsEqualTo(message);
        await Assert.That(ToolResults.WriteOutcomeOf(read)).IsNull();
        await Assert.That(ToolResults.WriteOutcomeOf(write)).IsEqualTo(WriteOutcome.Rejected);
    }

    [Test, Property("Requirement", "module-removal")]
    public async Task PostRetiredPromptAction_ReturnsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/submissions/evaluate");

        // Act
        using HttpResponseMessage response = await Sut.SendAsync(request, cancellationToken);

        // Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }
}
