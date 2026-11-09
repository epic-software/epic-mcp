using Epic.Mcp;
using System.Text;
using System.Text.Json;
using Epic.Labs.Findings;
using Epic.Domain.Reviews.PullRequest;
using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "labs-workspace-storage")]
public sealed class WorkspacePersistenceTests
{
    [Theory]
    [InlineData("flag", true, null, true)]
    [InlineData("finding", true, 0, true)]
    [InlineData("flag", false, 1, false)]
    public async Task ReviewProjection_SeparatesLikelihoodRationaleAndReproductionEvidence(
        string sourceKind, bool assessmentMatchesSource, int? runCount, bool closedBlock)
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        var services = new ServiceCollection();
        FindingsModule.ConfigureServices(services, database);
        await using var provider = services.BuildServiceProvider();

        var workspaceId = Guid.NewGuid();
        var repositoryId = Guid.NewGuid();
        var organizationId = Guid.NewGuid().ToString("D");
        await using (var context = EpicDbContextFactory.Create(database))
        {
            context.Add(new WorkspaceRow(workspaceId.ToString("D"), organizationId, "workspace", "Workspace"));
            context.Add(new WorkspaceRepositoryRow(repositoryId.ToString("D"), workspaceId.ToString("D"), organizationId, "Repo", "REPO", null));
            context.Set<RepositoryRow>().Add(new()
            {
                RepositoryId = repositoryId.ToString("D"),
                OrganizationId = organizationId,
                Origin = "Local"
            });
            await context.SaveChangesAsync();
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

        var review = provider.GetRequiredService<IWorkspaceReviewCatalog>();
        var snapshot = await review.ReadAsync(workspaceId, CancellationToken.None);
        var revision = Assert.Single(snapshot.Findings).CurrentRevision;
        Assert.Equal(assessment, revision.ClaimAssessment);
        Assert.Equal(assessmentMatchesSource ? rationale : null, revision.ClaimRationale);
        Assert.Equal(closedBlock ? likelihoodText : null, revision.Likelihood);
        Assert.Equal(runCount, revision.ReproductionRunCount);
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }
}
