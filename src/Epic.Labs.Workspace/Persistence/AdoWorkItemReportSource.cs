using System.Globalization;
using Epic.Ado.Connector;
using Epic.Ado.Connector.Reporting;

namespace Epic.Labs.Workspace.Persistence;

/// <summary>
/// Reuses the connector report pipeline without temporary files or Index dependencies.
/// </summary>
internal sealed class AdoWorkItemReportSource(ISettingsStore settings) : IWorkItemReportSource
{
    /// <inheritdoc />
    public async Task<WorkItemReport> ReadAsync(int workItemId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workItemId, 1);
        cancellationToken.ThrowIfCancellationRequested();
        var organization = settings.Read(cancellationToken).AzureDevOpsOrganizationUrl
            ?? throw new WorkItemReportAccessException("Choose an Azure DevOps organization in Settings before reading work items.");
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EPIC_ADO_PAT")))
            throw new WorkItemReportAccessException("Set EPIC_ADO_PAT on the Epic host with Azure DevOps work item read access.");
        try
        {
            using var connection = await AdoConnection.ConnectAsync(organization, cancellationToken);
            var context = await connection.RelatedWorkItems.RetrieveAsync(workItemId, cancellationToken);
            var sourceUrl = organization.AbsoluteUri.TrimEnd('/') + "/" + Uri.EscapeDataString(context.Root.Fields["System.TeamProject"])
                + "/_workitems/edit/" + workItemId.ToString(CultureInfo.InvariantCulture);
            return new(workItemId, context.Root.Title, sourceUrl, new MarkdownWriter().Render(context));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            throw new WorkItemReportAccessException("Could not read the complete Azure DevOps work item context. Check EPIC_ADO_PAT, the organization and work item read access.");
        }
    }
}
