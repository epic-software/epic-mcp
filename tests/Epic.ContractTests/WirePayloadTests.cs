using Epic.Modules.Designer;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

[Property("Boundary", "Contract")]
[Property("Requirement", "frontend-wire-payloads")]
public sealed class WirePayloadTests
{
    [Test]
    public async Task DesignerRead_EmptyDefinitionsAndProviders_UseTheFrontendWireContract(CancellationToken cancellationToken)
    {
        await using WireFixture host = await WireFixture.StartAsync(new DesignerModule());
        await CatalogSeed.EnsureRepositoryAsync(host.DatabasePath, cancellationToken: cancellationToken);
        Dictionary<string, object?> arguments = new() { ["workspaceId"] = CatalogSeed.Workspace };
        foreach (string tool in new[] { "designer_domain_list", "designer_work_item_provider_list" })
        {
            CallToolResult result = await host.Client.CallToolAsync(tool, arguments, cancellationToken: cancellationToken);
            await WebPayload.MatchAsync(tool, "empty", result, cancellationToken);
        }
    }
}
