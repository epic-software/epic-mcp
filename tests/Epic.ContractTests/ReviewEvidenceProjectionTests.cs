using System.Text;
using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Modules.Reviews;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.PullRequests;
using Epic.Reviews.Findings;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

[Property("Requirement", "review-evidence-projection")]
public sealed class ReviewEvidenceProjectionTests
{
    private readonly ServiceCollection _services = new();
    private ServiceProvider Sut => _services.BuildServiceProvider();

    [Test]
    [Arguments("flag", true, null, true)]
    [Arguments("finding", true, 0, true)]
    [Arguments("flag", false, 1, false)]
    public async Task ReviewProjection_SeparatesLikelihoodRationaleAndReproductionEvidence(
        string sourceKind, bool assessmentMatchesSource, int? runCount, bool closedBlock)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(database);
        _services.AddReviewsPersistence(database);
        _services.AddWorkspacePersistence(database);
        _services.AddSingleton<FindingService>();
        await using ServiceProvider provider = Sut;

        var workspaceId = Guid.NewGuid();
        var repositoryId = Guid.NewGuid();
        var organizationId = Guid.NewGuid().ToString("D");
        await using (EpicDbContext context = EpicDbContextFactory.Create(database))
        {
            context.InsertWorkspace(workspaceId.ToString("D"), organizationId, "workspace", "Workspace");
            context.InsertRepository(repositoryId.ToString("D"), organizationId, workspaceId.ToString("D"), "Local");
            context.InsertCheckout(repositoryId.ToString("D"), workspaceId.ToString("D"), organizationId, "Repo", "REPO", null);
        }

        const string rationale = "The handler writes a response header after enqueueing work.";
        const string likelihoodText = "Medium. Earlier request validation may reject the value.";
        var report = $"<!-- epic-text:other -->\r\nDifferent evidence.\r\n<!-- /epic-text:other -->\r\n"
            + $"<!-- epic-text:request-likelihood -->\r\n{likelihoodText}\r\n"
            + (closedBlock ? "<!-- /epic-text:request-likelihood -->" : "<!-- epic-text:unrelated -->");
        var assessment = assessmentMatchesSource ? $"ProductionDefect\r\nIntroduced\r\n{rationale}" : "A revised assessment.";
        var metadata = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            [sourceKind] = new
            {
                claimAssessment = new { claimKind = "ProductionDefect", changeRelationship = "Introduced", rationale },
                likelihood = new { key = "request-likelihood" }
            }
        });
        ExecutionPayload[]? runs = runCount switch
        {
            null => null,
            0 => [],
            _ => [new("Reproduced", "Reviewer", "HTTP 500")]
        };
        await provider.GetRequiredService<FindingService>().RegisterAsync(
            new("review-evidence", "Retained Finding", "Description", "owner", "repo", "r1", 1, "High",
                Convert.ToBase64String(Encoding.UTF8.GetBytes(report)), repositoryId,
                BlockMetadata: metadata, OptionalEvidence: new(ClaimAssessment: assessment, ReproductionReport: new("Send a request.", runs))),
            CancellationToken.None);

        IReviewQueryService review = provider.GetRequiredService<IReviewQueryService>();

        // Act
        ReviewSnapshot snapshot = await review.ReadAsync(new(workspaceId), CancellationToken.None);

        // Assert
        FindingSummary summary = await Assert.That(snapshot.Findings.Items).HasSingleItem();
        Reviews.Contracts.FindingDetail? detail = await review.FindFindingAsync(workspaceId, summary.Id, CancellationToken.None);
        EvidenceRevision revision = detail!.CurrentRevision;
        await Assert.That(revision.Evidence.ClaimAssessment).IsEqualTo(assessment);
        await Assert.That(revision.Presentation.ClaimRationale).IsEqualTo(assessmentMatchesSource ? rationale : null);
        await Assert.That(revision.Presentation.Likelihood).IsEqualTo(closedBlock ? likelihoodText : null);
        await Assert.That(revision.Evidence.Reproduction!.Runs?.Length).IsEqualTo(runCount);
    }
}
