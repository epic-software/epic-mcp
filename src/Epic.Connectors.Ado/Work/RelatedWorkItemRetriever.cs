using System.Globalization;
using Epic.Connectors.Ado.TestCases;

namespace Epic.Connectors.Ado.Work;

/// <summary>
/// Combines work item traversal and test step expansion so reports retain linked test coverage.
/// </summary>
public sealed class RelatedWorkItemRetriever(IWorkItemRetriever workItems, ITestCaseRetriever testCases) : IRelatedWorkItemRetriever
{
    /// <inheritdoc />
    public async Task<RelatedWorkItems> RetrieveAsync(int workItemId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workItemId, 1);
        cancellationToken.ThrowIfCancellationRequested();
        // Never raise the report depth above 1. Following more links can retrieve the whole backlog.
        var items = await workItems.RetrieveAsync(new RetrieveWorkItems([workItemId.ToString(CultureInfo.InvariantCulture)],
            FetchRelated: true, FetchChildren: true, FetchAttachments: true, FetchComments: true, Depth: 1), cancellationToken);
        var root = items.Single();
        var pending = new Stack<WorkItemInfo>([root]);
        var testCaseIds = new List<string>();
        while (pending.TryPop(out var item))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.Type == "Test Case")
                testCaseIds.Add(item.Id.ToString(CultureInfo.InvariantCulture));
            foreach (var linked in item.Children.Concat(item.Related))
                pending.Push(linked);
        }
        var expanded = testCaseIds.Count == 0 ? [] : await testCases.RetrieveAsync(testCaseIds, cancellationToken);
        return new(root, expanded);
    }
}
