using System.Net.Http.Headers;
using System.Text;
using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Infra.Hosted.Http;
using Epic.Mcp;
using Epic.Requests;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Works on the Designer models of a shared host from a connected PC: the remote services call the Designer API, which
/// runs the real local services and the pipeline of typed requests on the host's database.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedDesignerTests
{
    private const string Requirement = "designer-connected-storage";
    private const string NotAvailable = "This change is not available on a shared host.";

    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;

    /// <summary>
    /// Every read of the PC answers the record that the service of the host answers for the same data.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Reads_ArrangedModel_AnswerWhatTheLocalServicesAnswer(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        ConnectedDesignerModel model = await ConnectedDesignerModel.ArrangeAsync(host, cancellationToken);
        string[] expected = await model.ReadAsync(host.Local<IDesignerDefinitions>(), host.Local<IDesignerProcesses>(),
            host.Local<IDesignerRequirements>(), host.Local<IDesignerScenarioCreation>(), cancellationToken);

        // Act
        string[] actual = await model.ReadAsync(host.Remote<IDesignerDefinitions>(), host.Remote<IDesignerProcesses>(),
            host.Remote<IDesignerRequirements>(), host.Remote<IDesignerScenarioCreation>(), cancellationToken);

        // Assert
        await Assert.That(string.Join('\n', actual)).IsEqualTo(string.Join('\n', expected));
    }

    /// <summary>
    /// A change from the PC returns the record that the host's service then reads for the thing that changed.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Changes_FromThePc_ReturnWhatTheHostThenReads(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);

        // Act
        IReadOnlyList<(string Type, string Returned, string Expected)> changes = await ConnectedDesignerChanges.ApplyAsync(host, cancellationToken);

        // Assert
        await Assert.That(string.Join('\n', changes.Select(change => change.Returned)))
            .IsEqualTo(string.Join('\n', changes.Select(change => change.Expected)));
    }

    /// <summary>
    /// The host records one request for each change, with the signed-in subject as its asker and the door of the PC.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Changes_FromThePc_RecordOneRequestEachWithTheAskerAndTheDoor(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        IReadOnlyList<(string Type, string Returned, string Expected)> changes = await ConnectedDesignerChanges.ApplyAsync(host, cancellationToken);

        // Act
        (string Type, string Door, string? Asker)[] rows = host.Rows();

        // Assert
        await Assert.That(rows).IsEquivalentTo(changes.Select(change => (change.Type, "view_tool", (string?)ConnectedDesignerHost.Subject)),
            CollectionOrdering.Any);
    }

    /// <summary>
    /// The pipeline of the host demands the write action of Designer as a shared host, with the target as the request
    /// type writes it and the door of the PC, and no action of Workspace.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task SaveDomain_ThroughTheHost_DemandsOnlyTheDesignerWriteAction(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);

        // Act
        _ = await host.Remote<IDesignerDefinitions>().SaveDomainAsync(s_workspace, null, new("Billing", "Bills customers.", null, null, null, "Draft"),
            cancellationToken);

        // Assert
        await Assert.That(host.Demands.Select(check => (check.Action, check.Target, check.RequestType, check.Version, check.Installation, check.Door)))
            .IsEquivalentTo([(DesignerRequestActions.Write, DesignerAddress.OfWorkspace(s_workspace), SaveDomainRequest.TypeName, 1,
                InstallationKind.Shared, RequestDoor.ViewTool)]);
    }

    /// <summary>
    /// An edit with a version that is no longer current is a conflict, and the host keeps what it had.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task SaveDomain_OldVersion_ThrowsConflictAndLeavesTheHostUnchanged(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        ConnectedDesignerModel model = await ConnectedDesignerModel.ArrangeAsync(host, cancellationToken);
        IDesignerDefinitions local = host.Local<IDesignerDefinitions>();
        DomainDetail read = (await local.ReadDomainAsync(s_workspace, model.DomainId, cancellationToken)).Domain;
        DomainDetail current = await local.SaveDomainAsync(s_workspace, model.DomainId,
            new(read.Name, read.Purpose, "Orders and returns", null, null, read.ReviewStatus, read.Version), cancellationToken);

        // Act
        Task Stale() => host.Remote<IDesignerDefinitions>().SaveDomainAsync(s_workspace, model.DomainId,
            new("Renamed", read.Purpose, null, null, null, read.ReviewStatus, read.Version), cancellationToken);

        // Assert
        await Assert.That(Stale).ThrowsExactly<DesignerConflictException>();
        await Assert.That((await local.ReadDomainAsync(s_workspace, model.DomainId, cancellationToken)).Domain).IsEqualTo(current);
    }

    /// <summary>
    /// A read of a domain that does not exist is not found, on a host that states its contract.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ReadDomain_UnknownDomain_ThrowsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);

        // Act
        Task Read() => host.Remote<IDesignerDefinitions>().ReadDomainAsync(s_workspace, "DOM-missing", cancellationToken);

        // Assert
        await Assert.That(Read).ThrowsExactly<DesignerNotFoundException>();
    }

    /// <summary>
    /// A change in a domain that does not exist is refused by the host as not found.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task SaveConcept_UnknownDomain_ThrowsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);

        // Act
        Task Save() => host.Remote<IDesignerDefinitions>().SaveConceptAsync(s_workspace, "DOM-missing", null,
            new("Order", "A customer's request to buy.", "AggregateRoot", null, "Draft"), cancellationToken);

        // Assert
        await Assert.That(Save).ThrowsExactly<DesignerNotFoundException>();
    }

    /// <summary>
    /// A change that breaks a rule of the domain is a validation failure with the words of the host.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task SaveDomain_NameTooLong_ThrowsValidationWithTheMessageOfTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        var input = new DomainInput(new string('n', 201), "Bills customers.", null, null, null, "Draft");
        DesignerValidationException? local = await Assert.That(() => host.Local<IDesignerDefinitions>().SaveDomainAsync(s_workspace, null, input,
            cancellationToken)).ThrowsExactly<DesignerValidationException>();

        // Act
        Task Save() => host.Remote<IDesignerDefinitions>().SaveDomainAsync(s_workspace, null, input, cancellationToken);

        // Assert
        DesignerValidationException? remote = await Assert.That(Save).ThrowsExactly<DesignerValidationException>();
        await Assert.That(remote!.Message).IsEqualTo(local!.Message);
    }

    /// <summary>
    /// A caller without the read policy gets no data.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListDomains_WithoutTheReadPolicy_IsForbiddenWithoutData(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        _ = await host.Local<IDesignerDefinitions>().SaveDomainAsync(s_workspace, null, new("Billing", "Bills customers.", null, null, null, "Draft"),
            cancellationToken);
        _ = host.Granted.Remove("designer.read");

        // Act
        (int Status, string Body) answer = await host.SendAsync(new(HttpMethod.Get, $"/api/designer/v1/workspaces/{s_workspace:D}/domains"),
            cancellationToken);

        // Assert
        await Assert.That(answer).IsEqualTo((403, ""));
    }

    /// <summary>
    /// A caller without the write policy changes nothing.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Requests_WithoutTheWritePolicy_IsForbiddenAndChangesNothing(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        _ = host.Granted.Remove("designer.write");
        string body = $$"""
            {"type":"designer.save_domain","version":1,"requestId":"73000000-0000-0000-0000-000000000001",
             "target":"{{DesignerAddress.OfWorkspace(s_workspace)}}","input":{"name":"Billing","purpose":"Bills customers.","reviewStatus":"Draft"},
             "door":"view_tool"}
            """;
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/designer/v1/requests")
        {
            Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json"))
        };

        // Act
        (int Status, string Body) answer = await host.SendAsync(request, cancellationToken);

        // Assert
        await Assert.That((answer.Status, host.Rows().Length, (await host.Local<IDesignerDefinitions>().ListDomainsAsync(s_workspace, cancellationToken)).Length))
            .IsEqualTo((403, 0, 0));
    }

    /// <summary>
    /// A workspace that the caller may not see and one that does not exist get the same answer.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListDomains_HiddenAndUnknownWorkspace_AnswerTheSameNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);

        // Act
        (int, string) hidden = await host.SendAsync(new(HttpMethod.Get, $"/api/designer/v1/workspaces/{ConnectedDesignerHost.Hidden:D}/domains"),
            cancellationToken);
        (int, string) unknown = await host.SendAsync(new(HttpMethod.Get, "/api/designer/v1/workspaces/70000000-0000-0000-0000-0000000000ff/domains"),
            cancellationToken);

        // Assert
        await Assert.That((hidden, unknown)).IsEqualTo(((404, ""), (404, "")));
    }

    /// <summary>
    /// A host that cannot be reached is a failure of the storage, and a read leaves no doubt about a write.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListDomains_HostDown_ThrowsStorageFailure(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost down = new ScriptedHost().Fail(new HttpRequestException("The host is down.")).Fail(new HttpRequestException("The host is down."));
        using var transport = new HostTransport(down, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);

        // Act
        Task Read() => client.GetRequiredKeyedService<IDesignerDefinitions>(DesignerStorage.Connected).ListDomainsAsync(s_workspace, cancellationToken);

        // Assert
        DesignerStorageException? failure = await Assert.That(Read).ThrowsExactly<DesignerStorageException>();
        await Assert.That(failure!.OutcomeUnknown).IsFalse();
    }

    /// <summary>
    /// A removal is not offered on a shared host, and nothing is sent for it.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("field")]
    [Arguments("relationship")]
    [Arguments("requirement link")]
    public async Task Removal_OnASharedHost_IsNotAvailableAndSendsNothing(string removal, CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);
        IDesignerDefinitions definitions = client.GetRequiredKeyedService<IDesignerDefinitions>(DesignerStorage.Connected);
        IDesignerRequirements requirements = client.GetRequiredKeyedService<IDesignerRequirements>(DesignerStorage.Connected);

        // Act
        Task Remove() => removal switch
        {
            "field" => definitions.RemoveFieldAsync(s_workspace, "DOM-1", "CON-1", "FIELD-1", 1, cancellationToken),
            "relationship" => definitions.RemoveRelationshipAsync(s_workspace, "DOM-1", "CON-1", "customer", 1, cancellationToken),
            _ => requirements.UnlinkRequirementAsync(s_workspace, new Guid("73000000-0000-0000-0000-000000000002"), "REQ-1", cancellationToken)
        };

        // Assert
        DesignerValidationException? refused = await Assert.That(Remove).ThrowsExactly<DesignerValidationException>();
        await Assert.That((refused!.Message, host.Requests.Count)).IsEqualTo((NotAvailable, 0));
    }
}
