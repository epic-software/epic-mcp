using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.ContractTests.LocalCopy;
using Epic.Infra.Hosted.Http;
using Epic.Modules.Reviews.Live;
using Epic.Reviews.Live;
using Epic.Testing;

namespace Epic.ContractTests;

/// <summary>
/// Holds the fixtures that the shared frontend package publishes for every Reviews adapter to the answers of the PC client.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ReviewEnvelopeTests
{
    /// <summary>
    /// A host that answers the fixtures is read without a loss, so each file has every member of the records and no other one.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("frontend-wire-payloads")]
    public async Task ConnectedFindings_KeepTheRecordsOfTheSharedPackage(CancellationToken cancellationToken)
    {
        // Arrange
        JsonObject finding = Fixture("finding")["finding"]!.AsObject();
        ReviewAccount account = new(finding["workspaceId"]!.GetValue<Guid>(), finding["owner"]!.GetValue<string>());
        (Guid scan, Guid id) = (finding["scanId"]!.GetValue<Guid>(), finding["findingId"]!.GetValue<Guid>());
        using var transport = new HostTransport(new FixtureHost(), TimeSpan.FromSeconds(15));
        var host = new ReviewHost(new HostConnection(ConnectedIndex.Settings, transport, new PersonOnThisPc()), ConnectedIndex.Settings, TimeProvider.System);

        // Act
        WorkspaceFindingPage first = await host.SharedAsync(account, null, cancellationToken);
        WorkspaceFindingPage last = await host.SharedAsync(account, first.Next, cancellationToken);
        WorkspaceFindingDetail newest = await host.DetailAsync(account, scan, id, null, cancellationToken);
        WorkspaceFindingDetail oldest = await host.DetailAsync(account, scan, id, newest.Before, cancellationToken);

        // Assert
        await Equal("findings", first);
        await Equal("findings-last", last);
        await Equal("finding", newest);
        await Equal("finding-first", oldest);
    }

    /// <summary>The finding of the package is the one that the signed wire fixture carries.</summary>
    [Test]
    [EpicRequirement("frontend-wire-payloads")]
    [Arguments("finding")]
    [Arguments("finding-first")]
    public async Task SharedPackage_PublishesTheFindingOfTheSignedFixture(string fixture)
    {
        JsonObject signed = Read("tests", "Contracts", "reviews-api", "signed-update.json");

        await Assert.That(JsonNode.DeepEquals(JsonNode.Parse(signed["finding"]!.GetValue<string>()), Fixture(fixture)["finding"])).IsTrue();
    }

    private static async Task Equal(string name, object answer)
    {
        JsonNode actual = JsonSerializer.SerializeToNode(answer, JsonSerializerOptions.Web)!;
        JsonObject expected = Fixture(name);
        await Assert.That(JsonNode.DeepEquals(expected, actual)).IsTrue()
            .Because($"The answer for {name} differs. Expected {expected.ToJsonString()}; received {actual.ToJsonString()}");
    }

    private static JsonObject Fixture(string name) => Read("src", "web-features", "reviews", "fixtures", name + ".json");

    private static JsonObject Read(params string[] path) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine([RepositoryPaths.Root, .. path])))!.AsObject();

    /// <summary>Answers each read of the findings with the file that belongs to its place.</summary>
    private sealed class FixtureHost : HttpMessageHandler
    {
        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri address = request.RequestUri!;
            string name = address.AbsolutePath.Contains("/scans/", StringComparison.Ordinal)
                ? address.Query.Length == 0 ? "finding" : "finding-first"
                : address.Query.Length == 0 ? "findings" : "findings-last";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Fixture(name).ToJsonString(), Encoding.UTF8, "application/json")
            });
        }
    }
}
