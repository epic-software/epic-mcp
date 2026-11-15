using System.Text.RegularExpressions;
using Epic.Connectors.Ado.Reporting;
using Epic.Connectors.Ado.TestCases;
using Epic.Connectors.Ado.Work;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins work item retrieval (link depth, batching, test case expansion) and the Markdown report written from
/// it.
/// </summary>
[Trait("Requirement", "ado-related-work-items")]
public sealed class AdoWorkItemTests
{
    /// <summary>
    /// Pins the dossier template character for character with CRLF, and that its instructions name no index
    /// tool.
    /// </summary>
    [Fact, Trait("Requirement", "ado-work-item-index-document")]
    public void DossierTemplate_KeepsEvidenceAuthoringWithTheAdoSource()
    {
        const string expectedTemplate = """
            # Dossier: <title>

            ## Executive summary

            ## Facts
            | Id | Claim | Value | Valid for | Page | Sourced? |
            | --- | --- | --- | --- | --- | --- |

            # Requirements
            | Id | Claim | Value | Valid for | Page | Sourced? |
            | --- | --- | --- | --- | --- | --- |

            ## People
            | Name | Role and organization | What they did or said |
            | --- | --- | --- |

            ## Opinions
            | Holder | Position | Page |
            | --- | --- | --- |
            """;
        Assert.Equal(expectedTemplate.ReplaceLineEndings("\r\n"), WorkItemDossierTemplate.Markdown);
        Assert.Contains("Sourced?", WorkItemDossierTemplate.Instructions);
        Assert.Contains("Do not invent", WorkItemDossierTemplate.Instructions);
        Assert.DoesNotContain("index_", WorkItemDossierTemplate.Instructions);
        AssertCrLf(WorkItemDossierTemplate.Markdown);
    }

    /// <summary>
    /// Retrieves the root with its direct links only, expands the linked test case with its shared steps and
    /// writes all of it to one report file.
    /// </summary>
    [Fact]
    public async Task RetrieveAndWrite_StopsAfterOneHopAndExpandsDirectTestCases()
    {
        using var client = new WorkItemClient();
        using var cancellation = new CancellationTokenSource();
        client.Signal = cancellation.Token;
        client.Items[1] = Item(1, "User Story", Link(2), Link(6, "System.LinkTypes.Hierarchy-Reverse"),
            Link(7, "System.LinkTypes.Related"), Link(3, "Microsoft.VSTS.Common.TestedBy-Forward"), new WorkItemRelation
            {
                Rel = "AttachedFile",
                Url = "https://dev.azure.com/example/_apis/wit/attachments/11111111-1111-1111-1111-111111111111",
                Attributes = new Dictionary<string, object> { ["name"] = "spec.txt" }
            }, new WorkItemRelation { Rel = "Hyperlink", Url = "https://example.com/context" });
        client.Items[1].Fields["System.AssignedTo"] = new IdentityRef { DisplayName = "Reviewer" };
        client.Items[1].Fields["System.Description"] = "<p>First paragraph</p><p>Second | paragraph</p>";
        client.Items[1].Fields["System.CreatedDate"] = new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc);
        client.Items[2] = Item(2, "Task", Link(4), Link(7, "System.LinkTypes.Related"));
        client.Items[3] = TestCase(3, Link(1, "Microsoft.VSTS.Common.TestedBy-Reverse"));
        client.Items[4] = Item(4);
        client.Items[5] = TestCase(5);
        client.Items[6] = Item(6, "Feature", Link(1), Link(5, "Microsoft.VSTS.Common.TestedBy-Forward"));
        client.Items[7] = Item(7, "Bug", Link(1, "System.LinkTypes.Related"));
        client.Items[8] = SharedSteps();

        RelatedWorkItems context = await Retriever(client).RetrieveAsync(1, cancellation.Token);

        Assert.Equal(new[] { 1, 2, 3, 6, 7 }, Flatten(context.Root).Select(item => item.Id).Order());
        Assert.Equal(new[] { 2 }, context.Root.Children.Select(item => item.Id));
        Assert.Equal(new[] { 6, 7, 3 }, context.Root.Related.Select(item => item.Id));
        Assert.Equal(new[] { "First comment", "Second comment" }, context.Root.Comments.Select(comment => comment.Text));
        Assert.Equal("Reviewer", context.Root.AssignedTo);
        Assert.Equal("2026-11-05T10:00:00.0000000Z", context.Root.Fields["System.CreatedDate"]);
        TestCaseInfo testCase = Assert.Single(context.TestCases);
        Assert.Equal(3, testCase.Id);
        Assert.Equal(new[] { "<p>Open page</p>", "<p>Sign in</p>" }, testCase.Steps.Select(step => step.Action));
        Assert.Equal(8, testCase.Steps[1].SharedStepsId);
        Assert.DoesNotContain("Microsoft.VSTS.TCM.Steps", testCase.Fields.Keys);
        IOrderedEnumerable<int> requestedIds = client.Requests.SelectMany(request => request.Ids).Order();
        Assert.Equal(new[] { 1, 2, 3, 3, 6, 7, 8 }, requestedIds);

        using var report = new ReportDirectory();
        IMarkdownWriter writer = new MarkdownWriter();
        var path = await writer.WriteAsync(context, report.Path, cancellation.Token);
        var markdown = await File.ReadAllTextAsync(path, cancellation.Token);
        Assert.Equal(writer.Render(context), markdown);
        Assert.Equal(System.IO.Path.Combine(report.Path, "work-item-1.md"), path);
        Assert.Equal(5, Regex.Matches(markdown, @"(?m)^#{1,6} (User Story|Task|Feature|Bug|Test Case) \d+:").Count);
        Assert.Contains("Test Case 3: Item 3", markdown);
        Assert.Contains("1. Open page", markdown);
        Assert.Contains("Expected: Page loads", markdown);
        Assert.Contains("2. Sign in", markdown);
        Assert.Contains("Shared steps: 8", markdown);
        Assert.Contains("[spec.txt](https://dev.azure.com/example/_apis/wit/attachments/", markdown);
        Assert.Contains("First paragraph\r\nSecond | paragraph", markdown);
        Assert.Contains("First comment", markdown);
        Assert.Contains("Second comment", markdown);
        Assert.DoesNotContain("parameterizedString", markdown);
        Assert.DoesNotContain("Open pagePage loads", markdown);
        AssertCrLf(markdown);
    }

    /// <summary>
    /// Expands shared steps when the root itself is a test case.
    /// </summary>
    [Fact]
    public async Task RetrieveAndWrite_TestCaseRootExpandsSharedSteps()
    {
        using var client = new WorkItemClient();
        client.Items[5] = TestCase(5);
        client.Items[8] = SharedSteps();
        RelatedWorkItems context = await Retriever(client).RetrieveAsync(5, CancellationToken.None);
        using var report = new ReportDirectory();
        var path = await new MarkdownWriter().WriteAsync(context, report.Path, CancellationToken.None);
        var markdown = await File.ReadAllTextAsync(path);
        Assert.StartsWith("# Test Case 5: Item 5\r\n", markdown);
        Assert.Contains("Expected: Signed in", markdown);
        AssertCrLf(markdown);
    }

    /// <summary>
    /// Makes exactly one request for a root without links.
    /// </summary>
    [Fact]
    public async Task Retrieve_UnlinkedRootAvoidsTestCaseRequests()
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1);
        RelatedWorkItems context = await Retriever(client).RetrieveAsync(1, CancellationToken.None);
        Assert.Empty(context.Root.Children);
        Assert.Empty(context.Root.Related);
        Assert.Empty(context.TestCases);
        Assert.Single(client.Requests);
    }

    /// <summary>
    /// Fetches 405 linked items in batches of at most 200.
    /// </summary>
    [Fact]
    public async Task Retrieve_MoreThanTwoHundredLinksUsesBoundedBatches()
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1, "User Story", Enumerable.Range(2, 405).Select(id => Link(id)).ToArray());
        foreach (var id in Enumerable.Range(2, 405))
        {
            client.Items[id] = Item(id, "Task", Link(1, "System.LinkTypes.Hierarchy-Reverse"));
        }

        RelatedWorkItems context = await Retriever(client).RetrieveAsync(1, CancellationToken.None);
        Assert.Equal(405, context.Root.Children.Count);
        Assert.Equal(new[] { 1, 200, 200, 5 }, client.Requests.Select(request => request.Ids.Length));
        Assert.All(client.Requests, request => Assert.Equal(WorkItemExpand.Relations, request.Expand));
    }

    /// <summary>
    /// Follows a chain of links up to the requested depth and reads no comments on that path.
    /// </summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(4, 5)]
    public async Task Retrieve_FiniteDepthStopsAtRequestedLinkBoundary(int depth, int expectedCount)
    {
        using var client = new WorkItemClient();
        for (var id = 1; id <= 6; id++)
        {
            client.Items[id] = Item(id, "Task", Link(id + 1));
        }

        IReadOnlyList<WorkItemInfo> roots = await new WorkItemRetriever(client).RetrieveAsync(new RetrieveWorkItems(["1"], FetchChildren: true, Depth: depth), CancellationToken.None);
        Assert.Equal(expectedCount, Flatten(Assert.Single(roots)).Count());
        Assert.Empty(client.CommentRequests);
    }

    /// <summary>
    /// Places an item reachable by two paths on the shorter one, so its own links still fit within the depth.
    /// </summary>
    [Fact]
    public async Task Retrieve_ShortestPathPreservesDepthForFurtherLinks()
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1, "Task", Link(2), Link(4, "System.LinkTypes.Related"));
        client.Items[2] = Item(2, "Task", Link(3));
        client.Items[3] = Item(3, "Task", Link(4));
        client.Items[4] = Item(4, "Task", Link(5));
        client.Items[5] = Item(5);
        IReadOnlyList<WorkItemInfo> roots = await new WorkItemRetriever(client).RetrieveAsync(
            new RetrieveWorkItems(["1"], FetchRelated: true, FetchChildren: true, Depth: 2), CancellationToken.None);
        WorkItemInfo root = Assert.Single(roots);
        Assert.Equal(Enumerable.Range(1, 5), Flatten(root).Select(item => item.Id).Order());
        Assert.Equal(5, Assert.Single(Assert.Single(root.Related).Children).Id);
    }

    /// <summary>
    /// Rejects a depth of zero or below before any request.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Retrieve_NonpositiveDepthFailsBeforeProviderAccess(int depth)
    {
        using var client = new WorkItemClient();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => new WorkItemRetriever(client).RetrieveAsync(
            new RetrieveWorkItems(["1"], Depth: depth), CancellationToken.None));
        Assert.Empty(client.Requests);
    }

    /// <summary>
    /// Follows children and other relations independently, and skips relation expansion when both are off.
    /// </summary>
    [Theory]
    [InlineData(true, false, 2)]
    [InlineData(false, true, 3)]
    [InlineData(false, false, 1)]
    public async Task Retrieve_LinkFlagsControlChildrenAndOtherRelations(bool children, bool related, int count)
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1, "User Story", Link(2), Link(3, "System.LinkTypes.Hierarchy-Reverse"), Link(4, "System.LinkTypes.Related"));
        foreach (var id in Enumerable.Range(2, 3))
        {
            client.Items[id] = Item(id);
        }

        IReadOnlyList<WorkItemInfo> roots = await new WorkItemRetriever(client).RetrieveAsync(new RetrieveWorkItems(["1"], FetchRelated: related, FetchChildren: children), CancellationToken.None);
        Assert.Equal(count, Flatten(Assert.Single(roots)).Count());
        Assert.Equal(children || related ? WorkItemExpand.Relations : WorkItemExpand.None, client.Requests[0].Expand);
    }

    /// <summary>
    /// Deduplicates the requested roots and keeps each one a root, even when they link to each other.
    /// </summary>
    [Fact]
    public async Task Retrieve_DuplicateRootsRemainRootsDespiteTheirLinks()
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1, "Task", Link(2));
        client.Items[2] = Item(2, "Task", Link(1));
        IReadOnlyList<WorkItemInfo> roots = await new WorkItemRetriever(client).RetrieveAsync(new RetrieveWorkItems(["1", "2", "1"], FetchChildren: true), CancellationToken.None);
        Assert.Equal(new[] { 1, 2 }, roots.Select(item => item.Id));
        Assert.All(roots, root => Assert.Empty(root.Children));
        Assert.Single(client.Requests);
    }

    /// <summary>
    /// Rejects a root id of zero or below before any request.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Retrieve_InvalidRootFailsBeforeProviderAccess(int id)
    {
        using var client = new WorkItemClient();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Retriever(client).RetrieveAsync(id, CancellationToken.None));
        Assert.Empty(client.Requests);
    }

    /// <summary>
    /// Stops after the request in flight when the caller cancels. The next batch is not sent.
    /// </summary>
    [Fact]
    public async Task Retrieve_CancellationStopsBeforeTheNextLinkBatch()
    {
        using var client = new WorkItemClient();
        using var cancellation = new CancellationTokenSource();
        client.Signal = cancellation.Token;
        client.Items[1] = Item(1, "Task", Link(2));
        client.AfterRead = cancellation.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Retriever(client).RetrieveAsync(1, cancellation.Token));
        Assert.Single(client.Requests);
    }

    /// <summary>
    /// Sends nothing for a call that is already cancelled.
    /// </summary>
    [Fact]
    public async Task Retrieve_PreCanceledCallAvoidsProviderAccess()
    {
        using var client = new WorkItemClient();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Retriever(client).RetrieveAsync(1, cancellation.Token));
        Assert.Empty(client.Requests);
    }

    /// <summary>
    /// Fails the whole retrieval with the provider's own exception when a linked item cannot be read.
    /// </summary>
    [Fact]
    public async Task Retrieve_InaccessibleLinkedItemPropagatesFailure()
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1, "Task", Link(2));
        var failure = new UnauthorizedAccessException("Linked item is inaccessible.");
        client.ReadFailure = id => id == 2 ? failure : null;
        UnauthorizedAccessException error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Retriever(client).RetrieveAsync(1, CancellationToken.None));
        Assert.Same(failure, error);
    }

    /// <summary>
    /// Fails when a shared steps reference points at a work item of another type.
    /// </summary>
    [Fact]
    public async Task Retrieve_InvalidSharedStepTypePropagatesFailure()
    {
        using var client = new WorkItemClient();
        client.Items[5] = TestCase(5);
        client.Items[8] = Item(8);
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => Retriever(client).RetrieveAsync(5, CancellationToken.None));
        Assert.Contains("not a Shared Steps", error.Message);
    }

    /// <summary>
    /// Writes both report kinds with CRLF only, escaped table pipes and indented multi-line steps, under the
    /// file name of the kind.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Write_ExistingOverloadsRetainFieldsAndStepsWithCrLf(bool testCase)
    {
        using var report = new ReportDirectory();
        IMarkdownWriter writer = new MarkdownWriter();
        var fields = new Dictionary<string, string> { ["System.Description"] = "<p>First</p><p>Second</p>", ["Custom.Note"] = "A | B" };
        var path = testCase
            ? await writer.WriteAsync(new TestCaseInfo(5, "Title", "Active", null, fields, [new TestStep("Act\nAgain", "Done", null)]), report.Path, CancellationToken.None)
            : await writer.WriteAsync(new WorkItemInfo(1, "Task", "Title", "Active", null, fields, [], [], [], []), report.Path, CancellationToken.None);
        var markdown = await File.ReadAllTextAsync(path);
        Assert.Equal(testCase ? "test-case-5.md" : "work-item-1.md", System.IO.Path.GetFileName(path));
        Assert.Contains("First\r\nSecond", markdown);
        Assert.Contains("A \\| B", markdown);
        if (testCase)
        {
            Assert.Contains("1. Act\r\n   Again\r\n   Expected: Done", markdown);
        }

        AssertCrLf(markdown);
    }

    /// <summary>
    /// Creates no directory for a call that is already cancelled.
    /// </summary>
    [Fact]
    public async Task Write_PreCanceledCallCreatesNoDirectory()
    {
        using var report = new ReportDirectory();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var item = new WorkItemInfo(1, "Task", "Title", "Active", null, new Dictionary<string, string>(), [], [], [], []);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new MarkdownWriter().WriteAsync(new RelatedWorkItems(item, []), report.Path, cancellation.Token));
        Assert.False(Directory.Exists(report.Path));
    }

    /// <summary>
    /// Renders the same header and field table through all three entry points.
    /// </summary>
    [Theory]
    [InlineData("work-item")]
    [InlineData("test-case")]
    [InlineData("related")]
    public async Task Write_HeaderAndFieldOutputIsIdenticalAcrossEntryPoints(string entryPoint)
    {
        using var report = new ReportDirectory();
        var fields = new Dictionary<string, string>
        {
            ["System.Title"] = "Excluded duplicate title",
            ["System.State"] = "Excluded duplicate state",
            ["Custom.Note"] = "A | B",
            ["System.Description"] = "<p>First</p><p>Second</p>"
        };
        var item = new WorkItemInfo(5, "Test Case", "Title", "Active", "Reviewer", fields, [], [], [], []);
        var testCase = new TestCaseInfo(5, "Title", "Active", "Reviewer", fields, []);
        IMarkdownWriter writer = new MarkdownWriter();
        var path = entryPoint switch
        {
            "work-item" => await writer.WriteAsync(item, report.Path, CancellationToken.None),
            "test-case" => await writer.WriteAsync(testCase, report.Path, CancellationToken.None),
            _ => await writer.WriteAsync(new RelatedWorkItems(item with { Fields = new Dictionary<string, string>() }, [testCase]), report.Path, CancellationToken.None)
        };

        Assert.Equal("# Test Case 5: Title\r\n\r\n| | |\r\n| - | - |\r\n| State | Active |\r\n| Assigned to | Reviewer |\r\n| Note | A \\| B |\r\n\r\n## Description\r\n\r\nFirst\r\nSecond\r\n\r\n",
            await File.ReadAllTextAsync(path));
    }

    /// <summary>
    /// Pins that tag stripping applies to HTML values only.
    /// </summary>
    [Theory]
    [InlineData("Returns List<string> for every caller")]
    [InlineData("Fails when a < b and b > c")]
    public void Render_PlainTextWithAngleBrackets_KeepsTheText(string note)
    {
        var fields = new Dictionary<string, string> { ["Custom.Note"] = note };
        var item = new WorkItemInfo(1, "Task", "Title", "Active", null, fields, [], [], [], []);

        string markdown = new MarkdownWriter().Render(new RelatedWorkItems(item, []));

        Assert.Contains(note, markdown);
    }

    private static IRelatedWorkItemRetriever Retriever(WorkItemClient client)
    {
        var workItems = new WorkItemRetriever(client);
        return new RelatedWorkItemRetriever(workItems, new TestCaseRetriever(workItems));
    }

    private static WorkItem Item(int id, string type = "Task", params WorkItemRelation[] relations) => new()
    {
        Id = id,
        Fields = new Dictionary<string, object>
        {
            ["System.TeamProject"] = "Project",
            ["System.WorkItemType"] = type,
            ["System.Title"] = "Item " + id,
            ["System.State"] = "Active"
        },
        Relations = relations.ToList()
    };

    private static WorkItemRelation Link(int id, string relation = "System.LinkTypes.Hierarchy-Forward") => new()
    {
        Rel = relation,
        Url = "https://dev.azure.com/example/_apis/wit/workItems/" + id
    };

    private static WorkItem TestCase(int id, params WorkItemRelation[] relations)
    {
        WorkItem item = Item(id, "Test Case", relations);
        item.Fields["Microsoft.VSTS.TCM.Steps"] = "<steps><step><parameterizedString>&lt;p&gt;Open page&lt;/p&gt;</parameterizedString>" +
            "<parameterizedString>Page loads</parameterizedString></step><compref ref=\"8\" /></steps>";
        return item;
    }

    private static WorkItem SharedSteps()
    {
        WorkItem item = Item(8, "Shared Steps");
        item.Fields["Microsoft.VSTS.TCM.Steps"] = "<steps><step><parameterizedString>&lt;p&gt;Sign in&lt;/p&gt;</parameterizedString>" +
            "<parameterizedString>Signed in</parameterizedString></step></steps>";
        return item;
    }

    private static IEnumerable<WorkItemInfo> Flatten(WorkItemInfo root)
    {
        yield return root;
        foreach (WorkItemInfo? item in root.Children.Concat(root.Related).SelectMany(Flatten))
        {
            yield return item;
        }
    }

    private static void AssertCrLf(string text) => Assert.DoesNotMatch(@"(?<!\r)\n|\r(?!\n)", text);

    private sealed class ReportDirectory : IDisposable
    {
        internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "epic-ado-report-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (!Directory.Exists(Path))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(Path))
            {
                File.Delete(file);
            }

            Directory.Delete(Path);
        }
    }

    private sealed class WorkItemClient() : WorkItemTrackingHttpClient(new Uri("https://dev.azure.com/example"), new VssBasicCredential("", "test"))
    {
        internal Dictionary<int, WorkItem> Items { get; } = [];
        internal List<(int[] Ids, WorkItemExpand? Expand)> Requests { get; } = [];
        internal List<(int Id, string? Continuation)> CommentRequests { get; } = [];
        internal CancellationToken Signal { get; set; }
        internal Action? AfterRead { get; set; }
        internal Func<int, Exception?>? ReadFailure { get; set; }

        public override Task<List<WorkItem>> GetWorkItemsAsync(IEnumerable<int> ids, IEnumerable<string>? fields = null,
            DateTime? asOf = null, WorkItemExpand? expand = null, WorkItemErrorPolicy? errorPolicy = null,
            object? userState = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal(Signal, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var batch = ids.ToArray();
            Assert.InRange(batch.Length, 1, 200);
            Requests.Add((batch, expand));
            foreach (var id in batch)
            {
                if (ReadFailure?.Invoke(id) is { } failure)
                {
                    throw failure;
                }
            }

            var items = batch.Reverse().Select(id => Items[id]).ToList();
            AfterRead?.Invoke();
            return Task.FromResult(items);
        }

        public override Task<CommentList> GetCommentsAsync(string project, int workItemId, int? top = null,
            string? continuationToken = null, bool? includeDeleted = null, CommentExpandOptions? expand = null,
            CommentSortOrder? order = null, object? userState = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal(Signal, cancellationToken);
            Assert.Equal("Project", project);
            Assert.Equal(CommentSortOrder.Asc, order);
            cancellationToken.ThrowIfCancellationRequested();
            CommentRequests.Add((workItemId, continuationToken));
            return Task.FromResult(workItemId == 1 ? new CommentList
            {
                ContinuationToken = continuationToken is null ? "next" : null,
                Comments = [new Comment
                {
                    Id = continuationToken is null ? 1 : 2, Text = continuationToken is null ? "First comment" : "Second comment",
                    CreatedBy = new IdentityRef { DisplayName = "Author" }, CreatedDate = new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc)
                }]
            } : new CommentList { Comments = [] });
        }
    }
}
