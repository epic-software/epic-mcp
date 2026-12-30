using System.Globalization;
using Epic.Connectors.Ado.Reporting;
using Epic.Connectors.Ado.Rest.Addresses;
using Epic.Connectors.Ado.Transport;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts.WorkItems;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi;

namespace Epic.Connectors.Ado.Work;

/// <summary>
/// Reads one work item with its direct links from the organization in Settings and renders it as Markdown.
/// </summary>
/// <remarks>
/// The report is complete or it fails: a linked work item that cannot be read fails the whole report. The
/// service holds no mutable state and is safe to use from any thread.
/// </remarks>
internal sealed class AdoWorkItemReportService : IWorkItemReportService
{
    private readonly AdoSession _session;

    /// <summary>
    /// Creates the service on the session of its connector.
    /// </summary>
    internal AdoWorkItemReportService(AdoSession session) => _session = session;

    /// <inheritdoc />
    public async Task<WorkItemReportDto> GenerateReportAsync(int workItemId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workItemId, 1);
        try
        {
            return await _session.ReadAsync(
                nameof(GenerateReportAsync),
                _session.RequireConfiguredOrganizationAsync,
                static organization => organization,
                async (connection, organization, deadline) =>
                {
                    WorkItemTrackingHttpClient client = await connection
                        .GetClientAsync<WorkItemTrackingHttpClient>(deadline).ConfigureAwait(false);
                    WorkItemReportContext context = await new WorkItemReader(client, organization)
                        .ReadAsync(workItemId, deadline).ConfigureAwait(false);
                    return new WorkItemReportDto(
                        workItemId,
                        context.Root.Title,
                        CreateSourceUrl(organization, context.Root),
                        WorkItemMarkdown.Render(context),
                        WorkItemDossierTemplate.Markdown,
                        WorkItemDossierTemplate.Instructions);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (PullRequestAccessException failure)
        {
            // The session describes every failure in the connector's own words. The report contract carries that text only.
            throw new WorkItemReportAccessException(failure.Message);
        }
    }

    private static string CreateSourceUrl(AdoOrganizationUrl organization, WorkItemEvidence workItem) =>
        organization.Value.AbsoluteUri.TrimEnd('/')
        + "/" + Uri.EscapeDataString(workItem.Project)
        + "/_workitems/edit/" + workItem.Id.ToString(CultureInfo.InvariantCulture);
}
