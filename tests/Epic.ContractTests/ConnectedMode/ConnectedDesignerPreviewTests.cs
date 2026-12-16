using System.Net.Http.Json;
using System.Text.Json;
using Epic.Designer.Contracts;
using Epic.Testing;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Asks a shared host for a dry run of a scenario creation at <c>POST /api/designer/v1/workspaces/{id}/scenario-previews</c>.
/// A refusal carries the reason the service gave, which names only what the caller sent and the model of the workspace
/// of the route.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedDesignerPreviewTests
{
    private const string Requirement = "designer-connected-storage";

    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;

    /// <summary>
    /// A plan for a scenario that exists answers 409 with the reason of the service.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Preview_ScenarioThatExists_AnswersConflictWithTheReason(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        ConnectedDesignerModel model = await ConnectedDesignerModel.ArrangeAsync(host, cancellationToken);
        ScenarioCreationPlan plan = ConnectedDesignerModel.Plan(model.DomainId, "quote-request", "REQ-PRICE", Wording(model), 1);

        // Act
        (int Status, string Body) answer = await host.SendAsync(Preview(s_workspace, plan), cancellationToken);

        // Assert
        await Assert.That((answer.Status, Reason(answer.Body)))
            .IsEqualTo((409, (string?)"Scenario 'quote-request' already exists. Read the scenario catalogue before editing it."));
    }

    /// <summary>
    /// A plan that breaks a rule answers 400 with the reason of the service.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Preview_PlanThatBreaksARule_AnswersBadRequestWithTheReason(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        ConnectedDesignerModel model = await ConnectedDesignerModel.ArrangeAsync(host, cancellationToken);
        ScenarioCreationPlan plan = ConnectedDesignerModel.Plan(model.DomainId, "quote-preview", "REQ-PRICE", Wording(model), 1);
        plan = plan with { RootFlow = plan.RootFlow! with { Steps = [.. plan.RootFlow.Steps!, plan.RootFlow.Steps![0] with { Position = 1 }] } };

        // Act
        (int Status, string Body) answer = await host.SendAsync(Preview(s_workspace, plan), cancellationToken);

        // Assert
        await Assert.That((answer.Status, Reason(answer.Body))).IsEqualTo((400, (string?)"Step reference 'receive' is used more than once."));
    }

    /// <summary>
    /// A plan of another workspace than the one of the route is refused without a reason, so that nothing is said about
    /// the other workspace.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Preview_PlanOfAnotherWorkspaceThanTheRoute_IsRefusedWithoutABody(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        ConnectedDesignerModel model = await ConnectedDesignerModel.ArrangeAsync(host, cancellationToken);
        ScenarioCreationPlan plan = ConnectedDesignerModel.Plan(model.DomainId, "quote-preview", "REQ-PRICE", Wording(model), 1);

        // Act
        (int Status, string Body) answer = await host.SendAsync(Preview(ConnectedDesignerHost.Hidden, plan), cancellationToken);

        // Assert
        await Assert.That(answer).IsEqualTo((400, ""));
    }

    private static string? Reason(string body)
    {
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("message").GetString();
    }

    private static string Wording(ConnectedDesignerModel model) => model.Scenario.RequirementLinks.Single().Requirement.DescriptionVersion;

    private static HttpRequestMessage Preview(Guid workspaceId, ScenarioCreationPlan plan) =>
        new(HttpMethod.Post, $"/api/designer/v1/workspaces/{workspaceId:D}/scenario-previews")
        {
            Content = JsonContent.Create(plan, options: JsonSerializerOptions.Web)
        };
}
