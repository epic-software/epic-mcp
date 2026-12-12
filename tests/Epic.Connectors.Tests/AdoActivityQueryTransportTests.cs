using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Epic.Connectors.Ado.Transport;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.Tests;

/// <summary>
/// Checks that Azure Repos commit associations stay inside the approved workspace read grant.
/// </summary>
[Property("Requirement", "provider-credential-grants")]
public sealed class AdoActivityQueryTransportTests
{
    private const string Commit = "abcdef0123456789abcdef0123456789abcdef01";
    private const string Route = "/{organization}/{project}/_apis/git/repositories/{id}/pullrequestquery";
    private static readonly Uri s_organization = new("https://dev.azure.com/northwind");
    private static readonly Guid s_repository = Guid.Parse("4402c44f-ef18-4c1b-80bd-d92498490342");

    [Test]
    public async Task QueryCommitPullRequests_SendsOnlyTheAdmittedWorkspaceReadQuery()
    {
        CancellationToken cancellationToken = TestContext.Current!.Execution.CancellationToken;
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint(async (_, request, token) =>
        {
            await Assert.That(request.RequestUri!.AbsoluteUri).IsEqualTo(
                $"https://dev.azure.com/northwind/Sales%20West/_apis/git/repositories/{s_repository:D}/pullrequestquery?api-version=7.1");
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
            await Assert.That(request.Headers.Authorization?.Scheme).IsEqualTo("Basic");
            await Assert.That(request.Content!.Headers.ContentType?.MediaType).IsEqualTo("application/json");

            JsonElement body = await request.Content.ReadFromJsonAsync<JsonElement>(token);
            JsonElement queries = body.GetProperty("queries");
            await Assert.That(queries.GetArrayLength()).IsEqualTo(2);
            await Assert.That(queries[0].GetProperty("type").GetString()).IsEqualTo("lastMergeCommit");
            await Assert.That(queries[1].GetProperty("type").GetString()).IsEqualTo("commit");
            foreach (JsonElement query in queries.EnumerateArray())
            {
                JsonElement items = query.GetProperty("items");
                await Assert.That(items.GetArrayLength()).IsEqualTo(1);
                await Assert.That(items[0].GetString()).IsEqualTo(Commit);
            }
            return ProviderResilienceTests.Response(HttpStatusCode.OK);
        });
        using var transport = new AdoTransport(endpoint, TimeProvider.System);

        HttpStatusCode status = await transport.QueryCommitPullRequestsAsync(s_organization, "Sales West", s_repository, [CommitId()],
            Route, new ProviderCredential("AzureDevOps", ProviderGrant.Workspace, "synthetic-token"), TimeSpan.FromSeconds(10),
            (response, _) => Task.FromResult(response.StatusCode), cancellationToken);

        await Assert.That(status).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
    }

    [Test]
    public async Task QueryCommitPullRequests_RejectsHostCredentialBeforeSending()
    {
        CancellationToken cancellationToken = TestContext.Current!.Execution.CancellationToken;
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using var transport = new AdoTransport(endpoint, TimeProvider.System);
        var credential = new ProviderCredential("AzureDevOps", ProviderGrant.Host, "synthetic-token");

        await Assert.That(() => transport.QueryCommitPullRequestsAsync(s_organization, "Sales", s_repository, [CommitId()],
            Route, credential, TimeSpan.FromSeconds(10), (response, _) => Task.FromResult(response.StatusCode), cancellationToken))
            .ThrowsExactly<InvalidOperationException>();

        await Assert.That(endpoint.Attempts).IsEqualTo(0);
    }

    private static GitObjectId CommitId() => GitObjectId.TryParse(Commit, out GitObjectId? commit)
        ? commit : throw new InvalidOperationException("The test commit ID is invalid.");
}
