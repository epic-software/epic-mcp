using Epic.Designer.Contracts;
using Epic.Infra.Hosted.Http;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Reads the Designer models of a shared host from a connected PC: the remote services call the Designer API, which
/// runs the real local services on the host's database. The remote services change nothing.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedDesignerTests
{
    private const string Requirement = "designer-connected-storage";
    private const string NotOffered = "A connected Designer model is not changed from this PC; change the models on this PC instead.";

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
            host.Local<IDesignerRequirements>(), cancellationToken);

        // Act
        string[] actual = await model.ReadAsync(host.Remote<IDesignerDefinitions>(), host.Remote<IDesignerProcesses>(),
            host.Remote<IDesignerRequirements>(), cancellationToken);

        // Assert
        await Assert.That(string.Join('\n', actual)).IsEqualTo(string.Join('\n', expected));
    }

    /// <summary>
    /// A domain read on the PC carries each text the host keeps in the member it was saved to, so that no two members
    /// are swapped on the way.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ReadDomain_ArrangedModel_CarriesEachTextInItsOwnMember(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        ConnectedDesignerModel model = await ConnectedDesignerModel.ArrangeAsync(host, cancellationToken);

        // Act
        DomainModel read = await host.Remote<IDesignerDefinitions>().ReadDomainAsync(s_workspace, model.DomainId, cancellationToken);

        // Assert
        ConceptDetail order = read.Concepts.Single(concept => concept.Name == "Order");
        FieldDetail total = read.Fields.Single();
        await Assert.That((read.Domain.Name, read.Domain.Purpose, read.Domain.Scope, read.Domain.Exclusions, read.Domain.Notes, order.Definition,
                order.Kind, order.Notes, total.Name, total.DataType, total.Notes))
            .IsEqualTo(("Ordering", "Takes customer orders.", "Orders", "Returns", "Kept for a year", "A customer's request to buy.",
                (string?)"AggregateRoot", "Placed by a customer", "Total", "Money", "Includes tax"));
    }

    /// <summary>
    /// A flow read on the PC carries the label and the description of each step in their own members, and the parent of
    /// a child flow.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ReadFlow_ArrangedModel_CarriesEachTextInItsOwnMember(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        ConnectedDesignerModel model = await ConnectedDesignerModel.ArrangeAsync(host, cancellationToken);
        Guid root = model.Scenario.Flows.Single(flow => flow.Reference == "root").Id;
        Guid pricing = model.Scenario.Flows.Single(flow => flow.Reference == "pricing").Id;

        // Act
        ProcessFlowResult read = await host.Remote<IDesignerProcesses>().ReadFlowAsync(s_workspace, model.DomainId, pricing, cancellationToken);

        // Assert
        await Assert.That((read.Flow.Name, read.Flow.ParentFlowId, read.Flow.Position, read.Steps.Single().Label, read.Steps.Single().Description))
            .IsEqualTo(("Pricing", (Guid?)root, (int?)1, "Set price", "Retain the quoted price"));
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
    /// A workspace that the catalogue of the installation does not serve answers as one that does not exist. The
    /// catalogue is the same for every signed-in person: this is no isolation between people.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListDomains_WorkspaceTheCatalogueDoesNotServe_AnswersAsAnUnknownOne(CancellationToken cancellationToken)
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
        await Assert.That((failure!.Message, failure.OutcomeUnknown))
            .IsEqualTo(("The connected Designer is unavailable. Check your connection and sign-in.", false));
    }

    /// <summary>
    /// The remote services change nothing on the host: every change is refused with one sentence, and nothing is sent.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("save domain")]
    [Arguments("save concept")]
    [Arguments("create member")]
    [Arguments("save field")]
    [Arguments("remove field")]
    [Arguments("save relationship")]
    [Arguments("remove relationship")]
    [Arguments("save scenario")]
    [Arguments("reorder scenarios")]
    [Arguments("set scenario flow")]
    [Arguments("save flow")]
    [Arguments("link requirement")]
    [Arguments("unlink requirement")]
    [Arguments("edit requirement")]
    public async Task Change_ThroughARemoteService_IsRefusedAndSendsNothing(string change, CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);
        IDesignerDefinitions definitions = client.GetRequiredKeyedService<IDesignerDefinitions>(DesignerStorage.Connected);
        IDesignerProcesses processes = client.GetRequiredKeyedService<IDesignerProcesses>(DesignerStorage.Connected);
        IDesignerRequirements requirements = client.GetRequiredKeyedService<IDesignerRequirements>(DesignerStorage.Connected);
        var flow = new Guid("73000000-0000-0000-0000-000000000001");
        var step = new Guid("73000000-0000-0000-0000-000000000002");
        var concept = new ConceptInput("Order", "A customer's request to buy.", "AggregateRoot", null, "Draft");

        // Act
        Task Change() => change switch
        {
            "save domain" => definitions.SaveDomainAsync(s_workspace, null, new("Billing", "Bills customers.", null, null, null, "Draft"), cancellationToken),
            "save concept" => definitions.SaveConceptAsync(s_workspace, "DOM-1", null, concept, cancellationToken),
            "create member" => definitions.CreateMemberAsync(s_workspace, "DOM-1", "CON-1", "lines", concept, cancellationToken),
            "save field" => definitions.SaveFieldAsync(s_workspace, "DOM-1", "CON-1", null, new("Total", "Money", true, null), cancellationToken),
            "remove field" => definitions.RemoveFieldAsync(s_workspace, "DOM-1", "CON-1", "FIELD-1", 1, cancellationToken),
            "save relationship" => definitions.SaveRelationshipAsync(s_workspace, "DOM-1", "CON-1", "customer", "CON-2", "References", null,
                cancellationToken),
            "remove relationship" => definitions.RemoveRelationshipAsync(s_workspace, "DOM-1", "CON-1", "customer", 1, cancellationToken),
            "save scenario" => processes.SaveScenarioAsync(new(s_workspace, "DOM-1", "chase-payment", "Chase a payment",
                ConnectedDesignerModel.Narrative(0, null)), cancellationToken),
            "reorder scenarios" => processes.ReorderScenariosAsync(new(s_workspace, "DOM-1", "Sales", [new("chase-payment", 1)]), cancellationToken),
            "set scenario flow" => processes.SetScenarioFlowAsync(new(s_workspace, "DOM-1", "chase-payment", flow, 1), cancellationToken),
            "save flow" => processes.SaveFlowAsync(new(s_workspace, "DOM-1", flow, "Send an invoice", null, null), cancellationToken),
            "link requirement" => requirements.LinkRequirementAsync(new(s_workspace, step, "REQ-1", "Send every invoice."), cancellationToken),
            "unlink requirement" => requirements.UnlinkRequirementAsync(s_workspace, step, "REQ-1", cancellationToken),
            _ => requirements.EditRequirementAsync(new(s_workspace, "REQ-1", "Send every invoice on the day.", "v1"), cancellationToken)
        };

        // Assert
        DesignerValidationException? refused = await Assert.That(Change).ThrowsExactly<DesignerValidationException>();
        await Assert.That((refused!.Message, host.Requests.Count)).IsEqualTo((NotOffered, 0));
    }
}
