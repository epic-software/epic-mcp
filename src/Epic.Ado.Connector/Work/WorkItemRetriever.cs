using System.Globalization;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Ado.Connector.Work;

/// <summary>
/// Retrieves work items and their links through the Azure DevOps work item tracking client.
/// </summary>
public sealed class WorkItemRetriever(WorkItemTrackingHttpClient client) : IWorkItemRetriever
{
    private const int BatchSize = 200;
    private const string ChildLink = "System.LinkTypes.Hierarchy-Forward";
    private const string HierarchyLinkPrefix = "System.LinkTypes.Hierarchy";
    private const string AttachmentLink = "AttachedFile";
    private const string WorkItemUrlSegment = "/_apis/wit/workItems/";

    /// <inheritdoc />
    public Task<IReadOnlyList<WorkItemInfo>> RetrieveAsync(RetrieveWorkItems request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Depth, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(request.Depth, 2);
        var ids = request.WorkItemIds.Select(id => int.Parse(id, CultureInfo.InvariantCulture)).ToArray();
        return RetrieveAsync(ids, request, request.Depth, [], cancellationToken);
    }

    private async Task<IReadOnlyList<WorkItemInfo>> RetrieveAsync(int[] ids, RetrieveWorkItems request, int depth, HashSet<int> visited, CancellationToken cancellationToken)
    {
        var pending = ids.Where(visited.Add).ToArray();
        if (pending.Length == 0)
            return [];
        var expand = request.FetchChildren || request.FetchRelated || request.FetchAttachments ? WorkItemExpand.Relations : WorkItemExpand.None;
        var result = new List<WorkItemInfo>(pending.Length);
        foreach (var batch in pending.Chunk(BatchSize))
        {
            var items = await client.GetWorkItemsAsync(batch, expand: expand, cancellationToken: cancellationToken);
            foreach (var item in items)
                result.Add(await ToInfoAsync(item, request, depth, visited, cancellationToken));
        }
        return result;
    }

    private async Task<WorkItemInfo> ToInfoAsync(WorkItem item, RetrieveWorkItems request, int depth, HashSet<int> visited, CancellationToken cancellationToken)
    {
        var id = item.Id!.Value;
        var fields = item.Fields.Where(field => field.Value is not null).ToDictionary(field => field.Key, field => Text(field.Value));
        var relations = item.Relations ?? [];
        var follow = depth > 0;
        var children = request.FetchChildren && follow
            ? await RetrieveAsync(LinkedIds(relations, relation => relation.Rel == ChildLink), request, depth - 1, visited, cancellationToken)
            : [];
        var related = request.FetchRelated && follow
            ? await RetrieveAsync(LinkedIds(relations, relation => !relation.Rel.StartsWith(HierarchyLinkPrefix, StringComparison.Ordinal)), request, depth - 1, visited, cancellationToken)
            : [];
        var attachments = request.FetchAttachments
            ? relations.Where(relation => relation.Rel == AttachmentLink).Select(ToAttachment).ToArray()
            : [];
        var comments = request.FetchComments
            ? await CommentsAsync(fields["System.TeamProject"], id, cancellationToken)
            : [];
        return new(id, fields["System.WorkItemType"], fields["System.Title"], fields["System.State"], fields.GetValueOrDefault("System.AssignedTo"),
            fields, children, related, attachments, comments);
    }

    private async Task<IReadOnlyList<WorkItemComment>> CommentsAsync(string project, int workItemId, CancellationToken cancellationToken)
    {
        var result = new List<WorkItemComment>();
        string? continuationToken = null;
        do
        {
            var page = await client.GetCommentsAsync(project, workItemId, continuationToken: continuationToken, cancellationToken: cancellationToken);
            result.AddRange((page.Comments ?? []).Select(comment => new WorkItemComment(comment.Id, comment.CreatedBy.DisplayName, comment.CreatedDate, comment.Text)));
            continuationToken = page.ContinuationToken;
        }
        while (continuationToken is not null);
        return result;
    }

    private static int[] LinkedIds(IEnumerable<WorkItemRelation> relations, Func<WorkItemRelation, bool> predicate) => relations
        .Where(relation => relation.Url.Contains(WorkItemUrlSegment, StringComparison.OrdinalIgnoreCase) && predicate(relation))
        .Select(relation => int.Parse(LastSegment(relation.Url), CultureInfo.InvariantCulture))
        .ToArray();

    private static WorkItemAttachment ToAttachment(WorkItemRelation relation) =>
        new(Guid.Parse(LastSegment(relation.Url)), (string)relation.Attributes["name"], new Uri(relation.Url));

    private static string LastSegment(string url) => url[(url.LastIndexOf('/') + 1)..];

    private static string Text(object value) => value switch
    {
        IdentityRef identity => identity.DisplayName,
        DateTime date => date.ToString("o", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };
}
