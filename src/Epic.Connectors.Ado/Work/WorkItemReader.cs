using System.Globalization;
using Epic.Connectors.Ado.Transport;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado.Work;

/// <summary>
/// Reads one work item with the work items it links to directly, their attachments, their discussions and the
/// steps of the test cases among them.
/// </summary>
/// <remarks>
/// The reader follows links for one hop only. Following more can pull in a whole backlog. Everything it reads
/// from an answer is checked first, so a malformed answer is reported as such and never surfaces as a
/// programming error.
/// </remarks>
internal sealed class WorkItemReader
{
    /// <summary>
    /// The number of work items Azure DevOps returns for one request.
    /// </summary>
    private const int BatchSize = 200;

    /// <summary>
    /// The number of discussions that are read at the same time.
    /// </summary>
    private const int CommentConcurrency = 8;

    private const string ChildLink = "System.LinkTypes.Hierarchy-Forward";
    private const string AttachmentLink = "AttachedFile";
    private const string AttachmentNameAttribute = "name";
    private const string WorkItemUrlSegment = "/_apis/wit/workItems/";
    private const string UnknownAuthor = "Unknown";

    private readonly WorkItemTrackingHttpClient _client;
    private readonly AdoOrganizationUrl _organization;

    /// <summary>
    /// Creates the reader on the work item client of one open connection.
    /// </summary>
    internal WorkItemReader(WorkItemTrackingHttpClient client, AdoOrganizationUrl organization)
    {
        _client = client;
        _organization = organization;
    }

    /// <summary>
    /// Reads the work item and its direct links.
    /// </summary>
    /// <param name="rootId">The positive id of the work item.</param>
    /// <param name="cancellationToken">Cancels the read on behalf of the caller.</param>
    /// <returns>The work item with its children and its other linked work items.</returns>
    /// <exception cref="Epic.Reviews.Contracts.PullRequests.PullRequestAccessException">An answer is malformed.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    internal async Task<WorkItemReportContext> ReadAsync(int rootId, CancellationToken cancellationToken)
    {
        Dictionary<int, WorkItem> answers = await ReadItemsAsync([rootId], WorkItemExpand.Relations, cancellationToken).ConfigureAwait(false);
        (int[] childIds, int[] relatedIds) = ReadLinks(answers[rootId], rootId);
        int[] linkedIds = [.. childIds, .. relatedIds];
        if (linkedIds.Length > 0)
        {
            foreach (KeyValuePair<int, WorkItem> linked in await ReadItemsAsync(linkedIds, WorkItemExpand.Relations, cancellationToken).ConfigureAwait(false))
            {
                answers.Add(linked.Key, linked.Value);
            }
        }

        var facts = answers.ToDictionary(answer => answer.Key, answer => ReadFacts(answer.Key, answer.Value));
        Dictionary<int, IReadOnlyList<TestStep>> steps = await ReadStepsAsync(facts.Values, cancellationToken).ConfigureAwait(false);
        Dictionary<int, IReadOnlyList<WorkItemComment>> comments = await ReadCommentsAsync(facts.Values, cancellationToken).ConfigureAwait(false);

        WorkItemEvidence ToEvidence(int id)
        {
            Facts item = facts[id];
            return new WorkItemEvidence(
                id, item.Type, item.Title, item.State, item.AssignedTo, item.Project, item.Fields, item.Attachments,
                comments[id], steps.GetValueOrDefault(id) ?? []);
        }

        return new WorkItemReportContext(
            ToEvidence(rootId),
            childIds.Select(ToEvidence).ToArray(),
            relatedIds.Select(ToEvidence).ToArray());
    }

    /// <summary>
    /// Reads work items in batches and requires an answer for every id that was asked for.
    /// </summary>
    private async Task<Dictionary<int, WorkItem>> ReadItemsAsync(
        IReadOnlyCollection<int> ids, WorkItemExpand expand, CancellationToken cancellationToken)
    {
        var items = new Dictionary<int, WorkItem>();
        foreach (int[] batch in ids.Chunk(BatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<WorkItem> answer = await _client.GetWorkItemsAsync(
                batch, expand: expand, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (answer is null)
            {
                throw AdoFailure.InvalidResponse();
            }

            foreach (WorkItem? item in answer)
            {
                if (item?.Id is not { } id || item.Fields is null || !items.TryAdd(id, item))
                {
                    throw AdoFailure.InvalidResponse();
                }
            }
        }

        return ids.All(items.ContainsKey) ? items : throw AdoFailure.InvalidResponse();
    }

    /// <summary>
    /// Reads the ids the root links to. A child keeps its role when another link names it as well.
    /// </summary>
    private (int[] Children, int[] Related) ReadLinks(WorkItem root, int rootId)
    {
        (bool IsChild, int Id)[] links = (root.Relations ?? [])
            .Select(relation => relation ?? throw AdoFailure.InvalidResponse())
            .Where(relation => IsWorkItemLink(relation.Rel) && IsInOrganization(relation.Url))
            .Select(relation => (relation.Rel == ChildLink, ReadLinkedId(relation.Url)))
            .ToArray();
        var seen = new HashSet<int> { rootId };
        int[] children = links.Where(link => link.IsChild && seen.Add(link.Id)).Select(link => link.Id).ToArray();
        int[] related = links.Where(link => !link.IsChild && seen.Add(link.Id)).Select(link => link.Id).ToArray();
        return (children, related);
    }

    private static bool IsWorkItemLink(string? relation) =>
        relation?.StartsWith("System.LinkTypes.", StringComparison.Ordinal) == true
        || relation?.StartsWith("Microsoft.VSTS.Common.", StringComparison.Ordinal) == true
        || relation is "Microsoft.VSTS.TestCase.SharedStepReferencedBy-Forward"
            or "Microsoft.VSTS.TestCase.SharedStepReferencedBy-Reverse"
            or "Microsoft.VSTS.TestCase.SharedParameterReferencedBy-Forward"
            or "Microsoft.VSTS.TestCase.SharedParameterReferencedBy-Reverse";

    private bool IsInOrganization(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? address)
            || !address.AbsolutePath.Contains(WorkItemUrlSegment, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string path = address.Host.Equals(AdoOrganizationUrl.CloudHost, StringComparison.OrdinalIgnoreCase)
            ? address.Segments.ElementAtOrDefault(1) ?? string.Empty
            : string.Empty;
        var endpoint = new Uri(address.GetLeftPart(UriPartial.Authority) + "/" + path.Trim('/'));
        return AdoOrganizationUrl.TryCreate(endpoint, out AdoOrganizationUrl? organization) && organization.Key == _organization.Key;
    }

    private static int ReadLinkedId(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? address)
        && int.TryParse(LastPathSegment(address), NumberStyles.None, CultureInfo.InvariantCulture, out int id)
        && id > 0
            ? id
            : throw AdoFailure.InvalidResponse();

    /// <summary>
    /// Reads from one answer what the report shows, and rejects an answer without type, title, state or project.
    /// </summary>
    private static Facts ReadFacts(int id, WorkItem item)
    {
        var fields = item.Fields
            .Where(field => field.Value is not null)
            .ToDictionary(field => field.Key, field => ToText(field.Value));
        if (!fields.TryGetValue(WorkItemFields.Type, out string? type)
            || !fields.TryGetValue(WorkItemFields.Title, out string? title)
            || !fields.TryGetValue(WorkItemFields.State, out string? state)
            || !fields.TryGetValue(WorkItemFields.Project, out string? project))
        {
            throw AdoFailure.InvalidResponse();
        }

        // The steps are shown as a numbered list, so their XML is taken out of the fields.
        fields.Remove(WorkItemFields.Steps, out string? stepsXml);
        WorkItemAttachment[] attachments = (item.Relations ?? [])
            .Where(relation => relation?.Rel == AttachmentLink)
            .Select(ToAttachment)
            .ToArray();
        return new Facts(id, type, title, state, fields.GetValueOrDefault(WorkItemFields.AssignedTo), project, fields, attachments, stepsXml);
    }

    private static WorkItemAttachment ToAttachment(WorkItemRelation relation) =>
        Uri.TryCreate(relation.Url, UriKind.Absolute, out Uri? address)
        && Guid.TryParse(LastPathSegment(address), out Guid id)
        && relation.Attributes is { } attributes
        && attributes.TryGetValue(AttachmentNameAttribute, out object? name)
        && name is string fileName
            ? new WorkItemAttachment(id, fileName, address)
            : throw AdoFailure.InvalidResponse();

    /// <summary>
    /// Reads the steps of every test case, with the steps of the shared steps they refer to in their place.
    /// </summary>
    private async Task<Dictionary<int, IReadOnlyList<TestStep>>> ReadStepsAsync(
        IReadOnlyCollection<Facts> items, CancellationToken cancellationToken)
    {
        var own = items
            .Where(item => item.Type == WorkItemTypes.TestCase)
            .ToDictionary(item => item.Id, item => TestStepParser.Parse(item.StepsXml));
        int[] sharedIds = own.Values.SelectMany(steps => steps).Select(step => step.SharedStepsId).OfType<int>().Distinct().ToArray();
        if (sharedIds.Length == 0)
        {
            return own;
        }

        var shared = new Dictionary<int, TestStep[]>();
        foreach (KeyValuePair<int, WorkItem> answer in await ReadItemsAsync(sharedIds, WorkItemExpand.None, cancellationToken).ConfigureAwait(false))
        {
            Facts item = ReadFacts(answer.Key, answer.Value);
            if (item.Type != WorkItemTypes.SharedSteps)
            {
                throw AdoFailure.InvalidResponse();
            }

            // Shared steps cannot refer to other shared steps, so such a reference is left out.
            shared[answer.Key] = TestStepParser.Parse(item.StepsXml)
                .Where(step => step.SharedStepsId is null)
                .Select(step => step with { SharedStepsId = answer.Key })
                .ToArray();
        }

        return own.ToDictionary(
            entry => entry.Key,
            entry => (IReadOnlyList<TestStep>)entry.Value
                .SelectMany(step => step.SharedStepsId is { } sharedId ? shared[sharedId] : [step])
                .ToArray());
    }

    /// <summary>
    /// Reads the discussion of every work item, a few at a time.
    /// </summary>
    private async Task<Dictionary<int, IReadOnlyList<WorkItemComment>>> ReadCommentsAsync(
        IReadOnlyCollection<Facts> items, CancellationToken cancellationToken)
    {
        var comments = new Dictionary<int, IReadOnlyList<WorkItemComment>>();
        foreach (Facts[] batch in items.Chunk(CommentConcurrency))
        {
            IReadOnlyList<WorkItemComment>[] answers = await Task.WhenAll(
                batch.Select(item => ReadCommentsAsync(item.Project, item.Id, cancellationToken))).ConfigureAwait(false);
            for (int index = 0; index < batch.Length; index++)
            {
                comments[batch[index].Id] = answers[index];
            }
        }

        return comments;
    }

    private async Task<IReadOnlyList<WorkItemComment>> ReadCommentsAsync(string project, int workItemId, CancellationToken cancellationToken)
    {
        var comments = new List<WorkItemComment>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? continuationToken = null;
        do
        {
            CommentList page = await _client.GetCommentsAsync(
                project, workItemId, continuationToken: continuationToken, order: CommentSortOrder.Asc,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (page is null || (page.Comments?.Any(comment => comment is null) ?? false))
            {
                throw AdoFailure.InvalidResponse();
            }

            comments.AddRange((page.Comments ?? []).Select(comment => new WorkItemComment(
                comment.Id, comment.CreatedBy?.DisplayName ?? UnknownAuthor, ToUtc(comment.CreatedDate), comment.Text ?? string.Empty)));

            // A repeated continuation cannot advance the report, even after intervening pages.
            if (page.ContinuationToken is { } next && !seen.Add(next))
            {
                throw AdoFailure.InvalidResponse();
            }

            continuationToken = page.ContinuationToken;
        }
        while (continuationToken is not null);

        return comments;
    }

    /// <summary>
    /// Reads the last part of the path of an address, which is where Azure DevOps puts the id of what it links to.
    /// </summary>
    private static string LastPathSegment(Uri address) =>
        address.AbsolutePath[(address.AbsolutePath.LastIndexOf('/', StringComparison.Ordinal) + 1)..];

    /// <summary>
    /// Writes a field value as text: an identity by its display name, a date in ISO 8601.
    /// </summary>
    private static string ToText(object value) => value switch
    {
        IdentityRef identity => identity.DisplayName ?? string.Empty,
        DateTime date => date.ToString("o", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };

    /// <summary>
    /// Reads a date of the SDK as UTC. The SDK leaves the kind unspecified for a date that is UTC.
    /// </summary>
    private static DateTimeOffset ToUtc(DateTime value) => value.Kind == DateTimeKind.Unspecified
        ? new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc))
        : new DateTimeOffset(value.ToUniversalTime());

    /// <summary>
    /// What one answer says about a work item, before its discussion and its steps are read.
    /// </summary>
    private sealed record Facts(
        int Id,
        string Type,
        string Title,
        string State,
        string? AssignedTo,
        string Project,
        IReadOnlyDictionary<string, string> Fields,
        IReadOnlyList<WorkItemAttachment> Attachments,
        string? StepsXml);
}
