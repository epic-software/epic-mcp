using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Epic.Testing;

namespace Epic.Process.Tests;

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

    [Test, Property("Requirement", "http-input")]
    public async Task RegisterFinding_MissingRepository_ReturnsBadRequest(CancellationToken cancellationToken)
    {
        // Arrange
        var request = new { title = "Missing the repository" };

        // Act
        using HttpResponseMessage response = await HttpClientJsonExtensions.PostAsJsonAsync(Sut, "/api/actions/reviews.register", request, cancellationToken);

        // Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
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
