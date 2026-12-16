using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Designer.Requests;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Requests;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.DesignerRequests;

/// <summary>
/// Holds the contracts of the request types of Designer, as <c>designer_read</c> answers them, to what
/// <c>designer_change</c> takes in each kind of installation.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class DesignerRequestConformanceTests
{
    /// <summary>
    /// Lists the kinds of installation.
    /// </summary>
    /// <returns>Each kind.</returns>
    public static IEnumerable<InstallationKind> Kinds() => [InstallationKind.Standalone, InstallationKind.Connected, InstallationKind.Shared];

    /// <summary>
    /// Lists every version of every request type of Designer with each kind of installation that offers it.
    /// </summary>
    /// <returns>The kind, and the name and the version of the request type.</returns>
    public static IEnumerable<(InstallationKind Kind, string Type, int Version)> Offered() =>
        from kind in Kinds()
        from type in DesignerRequestTypes.All
        where type.ActionsIn(kind) is not null
        select (kind, type.Name, type.Version);

    /// <summary>
    /// The list at <c>epic://contracts/designer</c> names exactly the request types that the kind offers, each in
    /// its supported version, and <c>designer_change</c> takes exactly those names.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    [MethodDataSource(nameof(Kinds))]
    public async Task Catalogue_OfAnInstallation_NamesExactlyTheTypesItsKindOffers(InstallationKind kind, CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(kind, new CapabilityAuthorization(null), cancellationToken);
        string[] expected = [.. Offered().Where(offered => offered.Kind == kind).Select(offered => $$"""{{offered.Type}} {"version":{{offered.Version}},"state":"supported"}""")];

        // Act
        JsonObject catalogue = await door.ReadAsync("epic://contracts/designer", cancellationToken);

        // Assert
        Tool change = (await door.Client.ListToolsAsync(cancellationToken: cancellationToken))
            .Single(tool => tool.Name == DesignerRequestDoor.ChangeTool).ProtocolTool;
        string[] listed =
        [
            .. from entry in catalogue["requestTypes"]!.AsArray()
               from version in entry!["versions"]!.AsArray()
               select $"{entry["type"]} {version!.ToJsonString()}"
        ];
        string[] accepted = [.. change.InputSchema.GetProperty("properties").GetProperty("type").GetProperty("enum").EnumerateArray()
            .Select(name => name.GetString()!)];
        await Assert.That(catalogue["address"]!.GetValue<string>()).IsEqualTo("epic://contracts/designer");
        await Assert.That(catalogue["tool"]!.GetValue<string>()).IsEqualTo(DesignerRequestDoor.ChangeTool);
        await Assert.That(listed).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(accepted).IsEquivalentTo(Offered().Where(offered => offered.Kind == kind).Select(offered => offered.Type), CollectionOrdering.Matching);
    }

    /// <summary>
    /// The contract of every offered type is read through <c>designer_read</c> at its address, and its example names
    /// the type and is accepted by the schema of the same contract.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    [MethodDataSource(nameof(Offered))]
    public async Task Example_OfAContract_PassesTheSchemaOfThatContract(InstallationKind kind, string type, int version, CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(kind, new CapabilityAuthorization(null), cancellationToken);
        string address = ContractAddress.Of(type, version);

        // Act
        JsonObject contract = await door.ReadAsync(address, cancellationToken);

        // Assert
        JsonObject example = contract["example"]!.AsObject();
        JsonElement schema = JsonSerializer.SerializeToElement(contract["input"]);
        JsonElement input = JsonSerializer.SerializeToElement(example["input"]);
        await Assert.That(contract["address"]!.GetValue<string>()).IsEqualTo(address);
        await Assert.That((example["type"]!.GetValue<string>(), example["version"]!.GetValue<int>())).IsEqualTo((type, version));
        await Assert.That(schema.GetProperty("additionalProperties").GetBoolean()).IsFalse();
        await Assert.That(ToolArguments.Validate(schema, input.EnumerateObject().Select(member => KeyValuePair.Create(member.Name, member.Value))))
            .IsEmpty();
    }

    /// <summary>
    /// A result of <c>designer_read</c> has the shape its output schema declares, for the list of request types, a
    /// contract, the workspace and a domain alike.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-address-reads")]
    [EpicRequirement("designer-typed-requests")]
    public async Task ReadResults_OfContractsAndModels_HaveTheDeclaredShape(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        JsonObject example = await door.ExampleAsync(SaveDomainRequest.TypeName, cancellationToken);
        example["target"] = Epic.Designer.Addresses.DesignerAddress.OfWorkspace(DesignerRequestDoor.Workspace);
        string domain = (await door.ApplyAsync(example, cancellationToken))["effects"]![0]!["address"]!.GetValue<string>();
        Tool read = (await door.Client.ListToolsAsync(cancellationToken: cancellationToken))
            .Single(tool => tool.Name == DesignerRequestDoor.ReadTool).ProtocolTool;
        string[] addresses =
        [
            "epic://contracts/designer", ContractAddress.Of(SaveDomainRequest.TypeName, 1),
            Epic.Designer.Addresses.DesignerAddress.OfWorkspace(DesignerRequestDoor.Workspace), domain
        ];

        // Act
        CallToolResult[] results =
        [
            .. await Task.WhenAll(addresses.Select(address => door.Client.CallToolAsync(DesignerRequestDoor.ReadTool,
                new Dictionary<string, object?> { ["address"] = address }, cancellationToken: cancellationToken).AsTask()))
        ];

        // Assert
        await Assert.That(results.SelectMany(result => ToolSurface.ResultProblems(read, result))).IsEmpty();
    }

    /// <summary>
    /// The contract of a type that the kind does not offer is not there: <c>designer_read</c> answers it as an
    /// address that names nothing.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task Contract_OfATypeTheKindDoesNotOffer_IsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Shared, new CapabilityAuthorization(null),
            cancellationToken);

        // Act
        CallToolResult result = await door.Client.CallToolAsync(DesignerRequestDoor.ReadTool,
            new Dictionary<string, object?> { ["address"] = ContractAddress.Of(RemoveFieldRequest.TypeName, 1) }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That((result.IsError, ConnectedMode.ConnectedIndexServer.FailureOf(result).Kind))
            .IsEqualTo(((bool?)true, (string?)nameof(ModuleFailure.NotFound)));
    }
}
