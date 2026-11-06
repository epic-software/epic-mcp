using System.Globalization;
using Epic.Ado.Connector.TestCases;

namespace Epic.Ado.Connector.Work;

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
        var items = await workItems.RetrieveAsync(new RetrieveWorkItems([workItemId.ToString(CultureInfo.InvariantCulture)],
            FetchRelated: true, FetchChildren: true, FetchAttachments: true, FetchComments: true, Depth: int.MaxValue), cancellationToken);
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
