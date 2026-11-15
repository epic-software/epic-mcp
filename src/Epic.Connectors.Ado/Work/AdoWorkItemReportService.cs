using System.Globalization;
using Epic.Connectors.Ado.Reporting;
using Epic.Connectors.Ado.TestCases;
using Epic.Reviews.Contracts.WorkItems;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi;

namespace Epic.Connectors.Ado.Work;

/// <summary>
/// Collects ADO evidence and renders the same Markdown as the connector's file reports.
/// </summary>
public sealed class AdoWorkItemReportService(Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization, Func<string?> readToken) : IWorkItemReportService
{
    /// <inheritdoc />
    public async Task<WorkItemReportDto> GenerateReportAsync(int workItemId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workItemId, 1);
        cancellationToken.ThrowIfCancellationRequested();
        Uri configured = await readConfiguredOrganization(cancellationToken)
            ?? throw new WorkItemReportAccessException("Choose an Azure DevOps organization in Settings before reading work items.");
        if (!AdoOrganizationUrl.TryCreate(configured, out AdoOrganizationUrl? organization))
        {
            throw new WorkItemReportAccessException("The organization in Settings is not an Azure DevOps Services URL.");
        }

        var token = readToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new WorkItemReportAccessException("Set EPIC_ADO_PAT on the Epic host with Azure DevOps work item read access.");
        }

        try
        {
            using var connection = new AdoConnection(organization, token);
            var workItems = new WorkItemRetriever(await connection.GetClientAsync<WorkItemTrackingHttpClient>(cancellationToken));
            var retriever = new RelatedWorkItemRetriever(workItems, new TestCaseRetriever(workItems));
            RelatedWorkItems context = await retriever.RetrieveAsync(workItemId, cancellationToken);
            var sourceUrl = organization.Value.AbsoluteUri.TrimEnd('/') + "/" + Uri.EscapeDataString(context.Root.Fields["System.TeamProject"])
                + "/_workitems/edit/" + workItemId.ToString(CultureInfo.InvariantCulture);
            return new(workItemId, context.Root.Title, sourceUrl, new MarkdownWriter().Render(context),
                WorkItemDossierTemplate.Markdown, WorkItemDossierTemplate.Instructions);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            throw new WorkItemReportAccessException("Could not read the complete Azure DevOps work item context. Check EPIC_ADO_PAT, the organization and work item read access.");
        }
    }
}
