using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Mcp;
using Epic.Requests;
using Epic.Testing;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Sends typed requests to the route <c>POST /api/designer/v1/requests</c> of a shared host: through the one write
/// primitive that a PC keeps, which sends an envelope the caller built, and as raw bodies. The route records each
/// request as one of the door <c>http</c>, asked by the signed-in subject.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedDesignerRequestTests
{
    private const string Requirement = "designer-connected-storage";
    private const string Route = "/api/designer/v1/requests";

    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;
    private static readonly Guid s_request = new("75000000-0000-0000-0000-000000000001");

    /// <summary>
    /// A new request is applied and recorded once, as a request of the door <c>http</c> asked by the signed-in subject.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_NewRequest_IsAppliedAsAnHttpRequestOfTheSignedInPerson(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);

        // Act
        JsonElement receipt = await host.Api.SendAsync(SaveDomain(s_request, "Billing"), cancellationToken);

        // Assert
        await Assert.That((receipt.GetProperty("outcome").GetString(), receipt.GetProperty("requestId").GetGuid(), host.Rows().Single()))
            .IsEqualTo(("applied", s_request, (SaveDomainRequest.TypeName, "http", (string?)ConnectedDesignerHost.Subject)));
    }

    /// <summary>
    /// The pipeline of the host demands the write action of Designer as a shared host, with the target as the request
    /// type writes it and the door <c>http</c>, and no action of Workspace.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_NewRequest_DemandsOnlyTheDesignerWriteActionThroughTheHttpDoor(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);

        // Act
        _ = await host.Api.SendAsync(SaveDomain(s_request, "Billing"), cancellationToken);

        // Assert
        await Assert.That(host.Demands.Select(check => (check.Action, check.Target, check.RequestType, check.Version, check.Installation, check.Door)))
            .IsEquivalentTo([(DesignerRequestActions.Write, DesignerAddress.OfWorkspace(s_workspace), SaveDomainRequest.TypeName, 1,
                InstallationKind.Shared, RequestDoor.Http)]);
    }

    /// <summary>
    /// The same envelope sent again is a repeat: the host answers <c>already_applied</c> with the effects of the first
    /// send and records nothing more.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_SameRequestAgain_AnswersAlreadyAppliedWithTheSameEffects(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        JsonElement first = await host.Api.SendAsync(SaveDomain(s_request, "Billing"), cancellationToken);

        // Act
        JsonElement second = await host.Api.SendAsync(SaveDomain(s_request, "Billing"), cancellationToken);

        // Assert
        await Assert.That((second.GetProperty("outcome").GetString(), second.GetProperty("effects").GetRawText(), host.Rows().Length))
            .IsEqualTo(("already_applied", first.GetProperty("effects").GetRawText(), 1));
    }

    /// <summary>
    /// The same request ID with other content is refused as reused, and the host keeps what the first one made.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_SameIdOtherContent_IsRefusedAsReused(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        _ = await host.Api.SendAsync(SaveDomain(s_request, "Billing"), cancellationToken);

        // Act
        JsonElement receipt = await host.Api.SendAsync(SaveDomain(s_request, "Invoicing"), cancellationToken);

        // Assert
        await Assert.That((receipt.GetProperty("outcome").GetString(), receipt.GetProperty("code").GetString(), host.Rows().Length,
                (await host.Local<IDesignerDefinitions>().ListDomainsAsync(s_workspace, cancellationToken)).Single().Name))
            .IsEqualTo(("rejected", "request_id_reused", 1, "Billing"));
    }

    /// <summary>
    /// A request type that a shared host does not offer, such as a removal, answers as an unknown type.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_TypeASharedHostDoesNotOffer_AnswersUnknownType(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        var envelope = new RequestEnvelope(RemoveFieldRequest.TypeName, 1, s_request, DesignerAddress.OfField(s_workspace, "DOM-1", "CON-1", "FIELD-1"),
            JsonSerializer.SerializeToElement(new Dictionary<string, string> { [DesignerRequestTypes.ExpectedVersion] = "1" }),
            JsonSerializer.SerializeToElement(new { }));

        // Act
        JsonElement receipt = await host.Api.SendAsync(envelope, cancellationToken);

        // Assert
        await Assert.That((receipt.GetProperty("outcome").GetString(), receipt.GetProperty("code").GetString(), host.Rows().Length))
            .IsEqualTo(("rejected", "unknown_type", 0));
    }

    /// <summary>
    /// A request on a workspace that the catalogue of the host does not serve answers as one on a workspace that does
    /// not exist.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_WorkspaceTheCatalogueDoesNotServe_AnswersAsAnUnknownOne(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        RequestEnvelope hidden = SaveDomain(s_request, "Billing") with { Target = DesignerAddress.OfWorkspace(ConnectedDesignerHost.Hidden) };
        RequestEnvelope unknown = SaveDomain(new Guid("75000000-0000-0000-0000-000000000002"), "Billing") with
        {
            Target = DesignerAddress.OfWorkspace(new Guid("70000000-0000-0000-0000-0000000000ff"))
        };

        // Act
        JsonElement[] receipts = [await host.Api.SendAsync(hidden, cancellationToken), await host.Api.SendAsync(unknown, cancellationToken)];

        // Assert
        (string?, string?, string?) refusal = ("rejected", "not_found", "The workspace is unavailable.");
        await Assert.That((Refusal(receipts[0]), Refusal(receipts[1]), host.Rows().Length)).IsEqualTo((refusal, refusal, 0));
    }

    private static (string? Outcome, string? Code, string? Message) Refusal(JsonElement receipt) =>
        (receipt.GetProperty("outcome").GetString(), receipt.GetProperty("code").GetString(), receipt.GetProperty("message").GetString());

    /// <summary>
    /// A body that is not exactly a typed request is refused with 400 before the pipeline runs: a member the contract
    /// does not have, such as a door, a member twice, a missing member, or nesting deeper than the reader takes.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("door")]
    [Arguments("duplicate")]
    [Arguments("missing")]
    [Arguments("depth")]
    public async Task Requests_MalformedBody_IsRefusedAndChangesNothing(string fault, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        string target = DesignerAddress.OfWorkspace(s_workspace);
        string input = """{"name":"Billing","purpose":"Bills customers.","reviewStatus":"Draft"}""";
        string body = fault switch
        {
            "door" => $$$"""{"type":"designer.save_domain","version":1,"requestId":"{{{s_request:D}}}","target":"{{{target}}}","input":{{{input}}},"door":"view_tool"}""",
            "duplicate" => $$$"""{"type":"designer.save_domain","type":"designer.save_domain","version":1,"requestId":"{{{s_request:D}}}","target":"{{{target}}}","input":{{{input}}}}""",
            "missing" => $$$"""{"type":"designer.save_domain","version":1,"target":"{{{target}}}","input":{{{input}}}}""",
            _ => $$$"""{"type":"designer.save_domain","version":1,"requestId":"{{{s_request:D}}}","target":"{{{target}}}","input":{"name":{{{new string('[', 70)}}}{{{new string(']', 70)}}}}}"""
        };

        // Act
        (int Status, string Body) answer = await host.SendAsync(Post(body, "application/json"), cancellationToken);

        // Assert
        await Assert.That((answer.Status, host.Rows().Length)).IsEqualTo((400, 0));
    }

    /// <summary>
    /// A body in a charset that has no encoding is refused as a body that cannot be read, not as a failure of the host.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Requests_CharsetWithoutAnEncoding_IsRefusedAsABadRequest(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        string body = $$$"""
            {"type":"designer.save_domain","version":1,"requestId":"{{{s_request:D}}}","target":"{{{DesignerAddress.OfWorkspace(s_workspace)}}}",
             "input":{"name":"Billing","purpose":"Bills customers.","reviewStatus":"Draft"}}
            """;

        // Act
        (int Status, string Body) answer = await host.SendAsync(Post(body, "application/json; charset=bogus"), cancellationToken);

        // Assert
        await Assert.That((answer.Status, host.Rows().Length)).IsEqualTo((400, 0));
    }

    /// <summary>
    /// A shared host records who asked, so a sign-in without a subject is refused and changes nothing.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_SignInWithoutASubject_IsForbiddenAndChangesNothing(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, subject: "");

        // Act
        Task Send() => host.Api.SendAsync(SaveDomain(s_request, "Billing"), cancellationToken);

        // Assert
        DesignerStorageException? refused = await Assert.That(Send).ThrowsExactly<DesignerStorageException>();
        await Assert.That((refused!.Message, refused.OutcomeUnknown, host.Rows().Length))
            .IsEqualTo(("Access to the connected Designer was refused.", false, 0));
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
        string body = $$$"""
            {"type":"designer.save_domain","version":1,"requestId":"{{{s_request:D}}}","target":"{{{DesignerAddress.OfWorkspace(s_workspace)}}}",
             "input":{"name":"Billing","purpose":"Bills customers.","reviewStatus":"Draft"}}
            """;

        // Act
        (int Status, string Body) answer = await host.SendAsync(Post(body, "application/json"), cancellationToken);

        // Assert
        await Assert.That((answer.Status, host.Rows().Length, (await host.Local<IDesignerDefinitions>().ListDomainsAsync(s_workspace, cancellationToken)).Length))
            .IsEqualTo((403, 0, 0));
    }

    private static RequestEnvelope SaveDomain(Guid requestId, string name) =>
        new(SaveDomainRequest.TypeName, 1, requestId, DesignerAddress.OfWorkspace(s_workspace), null,
            JsonSerializer.SerializeToElement(new { name, purpose = "Bills customers.", reviewStatus = "Draft" }));

    private static HttpRequestMessage Post(string body, string contentType) => new(HttpMethod.Post, Route)
    {
        Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)) { Headers = { ContentType = MediaTypeHeaderValue.Parse(contentType) } }
    };
}
