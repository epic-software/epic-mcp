using System.Net;
using System.Text.RegularExpressions;
using Epic.Connectors.Ado;
using Epic.Workspace.Contracts.WorkItems;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the work item report: which work items it reads (one hop, bounded batches, shared steps), what its
/// Markdown looks like and how it fails.
/// </summary>
[Trait("Requirement", "ado-related-work-items")]
public sealed class AdoWorkItemTests
{
    private const string ProviderText = "provider-detail-that-must-stay-inside";

    /// <summary>
    /// Supplies the dossier template character for character with CRLF, and instructions that name no index
    /// tool.
    /// </summary>
    [Fact, Trait("Requirement", "ado-work-item-index-document")]
    public async Task Report_SuppliesTheDossierFormatOfTheAdoSource()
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
        using var client = new WorkItemClient();
        client.Items[1] = Item(1);

        WorkItemReportDto report = await Reports(client).GenerateReportAsync(1, CancellationToken.None);

        Assert.Equal(expectedTemplate.ReplaceLineEndings("\r\n"), report.DossierTemplate);
        Assert.Contains("Sourced?", report.Instructions, StringComparison.Ordinal);
        Assert.Contains("Do not invent", report.Instructions, StringComparison.Ordinal);
        Assert.DoesNotContain("index_", report.Instructions, StringComparison.Ordinal);
        AssertCrLf(report.DossierTemplate);
    }

    /// <summary>
    /// Reads the root with its direct links only, expands the linked test case with its shared steps and
    /// renders all of it as one report.
    /// </summary>
    [Fact]
    public async Task Report_StopsAfterOneHopAndExpandsDirectTestCases()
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

        WorkItemReportDto report = await Reports(client).GenerateReportAsync(1, cancellation.Token);

        Assert.Equal(1, report.WorkItemId);
        Assert.Equal("Item 1", report.Title);
        Assert.Equal("https://dev.azure.com/example/Project/_workitems/edit/1", report.SourceUrl);
        Assert.Equal(new[] { new[] { 1 }, [2, 6, 7, 3], [8] }, client.Requests.Select(request => request.Ids));
        Assert.Equal(new WorkItemExpand?[] { WorkItemExpand.Relations, WorkItemExpand.Relations, WorkItemExpand.None },
            client.Requests.Select(request => request.Expand));
        Assert.Equal(new[] { 1, 2, 3, 6, 7 }, client.CommentRequests.Where(request => request.Continuation is null).Select(request => request.Id).Order());

        string markdown = report.Markdown;
        Assert.StartsWith("# User Story 1: Item 1\r\n", markdown, StringComparison.Ordinal);
        Assert.Equal(new[] { "User Story 1", "Task 2", "Feature 6", "Bug 7", "Test Case 3" },
            Regex.Matches(markdown, @"(?m)^#{1,6} ((User Story|Task|Feature|Bug|Test Case) \d+):").Select(match => match.Groups[1].Value));
        Assert.Contains("| Assigned to | Reviewer |", markdown, StringComparison.Ordinal);
        Assert.Contains("| CreatedDate | 2026-11-05T10:00:00.0000000Z |", markdown, StringComparison.Ordinal);
        Assert.True(markdown.IndexOf("## Children", StringComparison.Ordinal) < markdown.IndexOf("## Related", StringComparison.Ordinal));
        Assert.Contains("### Test Case 3: Item 3", markdown, StringComparison.Ordinal);
        Assert.Contains("1. Open page", markdown, StringComparison.Ordinal);
        Assert.Contains("Expected: Page loads", markdown, StringComparison.Ordinal);
        Assert.Contains("2. Sign in", markdown, StringComparison.Ordinal);
        Assert.Contains("Shared steps: 8", markdown, StringComparison.Ordinal);
        Assert.Contains("[spec.txt](https://dev.azure.com/example/_apis/wit/attachments/", markdown, StringComparison.Ordinal);
        Assert.Contains("First paragraph\r\nSecond | paragraph", markdown, StringComparison.Ordinal);
        Assert.Contains("**Author**, 2026-11-05 10:00", markdown, StringComparison.Ordinal);
        Assert.Contains("First comment", markdown, StringComparison.Ordinal);
        Assert.Contains("Second comment", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("parameterizedString", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Open pagePage loads", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Item 4", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Item 5", markdown, StringComparison.Ordinal);
        AssertCrLf(markdown);
    }

    /// <summary>
    /// Expands shared steps when the root itself is a test case.
    /// </summary>
    [Fact]
    public async Task Report_TestCaseRootExpandsSharedSteps()
    {
        using var client = new WorkItemClient();
        client.Items[5] = TestCase(5);
        client.Items[8] = SharedSteps();

        string markdown = (await Reports(client).GenerateReportAsync(5, CancellationToken.None)).Markdown;

        Assert.StartsWith("# Test Case 5: Item 5\r\n", markdown, StringComparison.Ordinal);
        Assert.Contains("Expected: Signed in", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("| Steps |", markdown, StringComparison.Ordinal);
        AssertCrLf(markdown);
    }

    /// <summary>
    /// Keeps the steps that follow a shared steps reference. Azure DevOps nests them inside the reference, so
    /// they are read in document order at any depth.
    /// </summary>
    [Fact]
    public async Task Report_StepsNestedInASharedStepsReference_AreKeptInExecutionOrder()
    {
        using var client = new WorkItemClient();
        client.Items[5] = Item(5, "Test Case");
        client.Items[5].Fields["Microsoft.VSTS.TCM.Steps"] = "<steps id=\"0\" last=\"4\"><step id=\"2\" type=\"ActionStep\">" +
            "<parameterizedString>First</parameterizedString><parameterizedString/><description/></step>" +
            "<compref id=\"3\" ref=\"8\"><step id=\"4\" type=\"ValidateStep\"><parameterizedString>Last</parameterizedString>" +
            "<parameterizedString>Done</parameterizedString><description/></step></compref></steps>";
        client.Items[8] = SharedSteps();

        string markdown = (await Reports(client).GenerateReportAsync(5, CancellationToken.None)).Markdown;

        Assert.Contains("1. First\r\n2. Sign in\r\n   Expected: Signed in\r\n   Shared steps: 8\r\n3. Last\r\n   Expected: Done\r\n", markdown, StringComparison.Ordinal);
    }

    /// <summary>
    /// Makes exactly one work item request for a root without links.
    /// </summary>
    [Fact]
    public async Task Report_UnlinkedRootMakesOneWorkItemRequest()
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1);

        string markdown = (await Reports(client).GenerateReportAsync(1, CancellationToken.None)).Markdown;

        Assert.Single(client.Requests);
        Assert.DoesNotContain("## Children", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("## Related", markdown, StringComparison.Ordinal);
    }

    /// <summary>
    /// Fetches 405 linked items in batches of at most 200 and reads the discussion of each item once.
    /// </summary>
    [Fact]
    public async Task Report_MoreThanTwoHundredLinksUsesBoundedBatches()
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1, "User Story", Enumerable.Range(2, 405).Select(id => Link(id)).ToArray());
        foreach (int id in Enumerable.Range(2, 405))
        {
            client.Items[id] = Item(id, "Task", Link(1, "System.LinkTypes.Hierarchy-Reverse"));
        }

        string markdown = (await Reports(client).GenerateReportAsync(1, CancellationToken.None)).Markdown;

        Assert.Equal(405, Regex.Matches(markdown, @"(?m)^### Task \d+:").Count);
        Assert.Equal(new[] { 1, 200, 200, 5 }, client.Requests.Select(request => request.Ids.Length));
        Assert.All(client.Requests, request => Assert.Equal(WorkItemExpand.Relations, request.Expand));
        Assert.Equal(Enumerable.Range(1, 406), client.CommentRequests.Where(request => request.Continuation is null).Select(request => request.Id).Order());
    }

    /// <summary>
    /// Follows links for one hop: a work item behind a linked work item is not read.
    /// </summary>
    [Fact]
    public async Task Report_FollowsLinksForOneHopOnly()
    {
        using var client = new WorkItemClient();
        for (int id = 1; id <= 4; id++)
        {
            client.Items[id] = Item(id, "Task", Link(id + 1));
        }

        string markdown = (await Reports(client).GenerateReportAsync(1, CancellationToken.None)).Markdown;

        Assert.Equal(new[] { 1, 2 }, client.Requests.SelectMany(request => request.Ids));
        Assert.DoesNotContain("Item 3", markdown, StringComparison.Ordinal);
    }

    /// <summary>
    /// Shows a work item that is linked as a child and in another way once, as a child.
    /// </summary>
    [Fact]
    public async Task Report_WorkItemLinkedTwice_AppearsOnceAsAChild()
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1, "Task", Link(2, "System.LinkTypes.Related"), Link(2), Link(1, "System.LinkTypes.Related"));
        client.Items[2] = Item(2);

        string markdown = (await Reports(client).GenerateReportAsync(1, CancellationToken.None)).Markdown;

        Assert.Equal(new[] { new[] { 1 }, [2] }, client.Requests.Select(request => request.Ids));
        Assert.Contains("## Children", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("## Related", markdown, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(markdown, @"(?m)^### Task 2:"));
    }

    /// <summary>
    /// Rejects a root id of zero or below before any request.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Report_InvalidRootFailsBeforeProviderAccess(int id)
    {
        using var client = new WorkItemClient();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Reports(client).GenerateReportAsync(id, CancellationToken.None));

        Assert.Empty(client.Requests);
    }

    /// <summary>
    /// Sends nothing for a call that is already cancelled.
    /// </summary>
    [Fact]
    public async Task Report_PreCanceledCallAvoidsProviderAccess()
    {
        using var client = new WorkItemClient();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Reports(client).GenerateReportAsync(1, cancellation.Token));

        Assert.Empty(client.Requests);
    }

    /// <summary>
    /// Surfaces the caller's own token when the caller cancels while the provider is read. The next batch is
    /// not sent.
    /// </summary>
    [Fact]
    public async Task Report_CancelledByTheCaller_SurfacesTheCallersToken()
    {
        using var client = new WorkItemClient();
        using var cancellation = new CancellationTokenSource();
        client.Signal = cancellation.Token;
        client.Items[1] = Item(1, "Task", Link(2));
        client.AfterRead = cancellation.Cancel;

        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Reports(client).GenerateReportAsync(1, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Single(client.Requests);
    }

    /// <summary>
    /// Fails the whole report when a linked item cannot be read. There is no partial report.
    /// </summary>
    [Fact]
    public async Task Report_InaccessibleLinkedItem_FailsTheWholeReport()
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1, "Task", Link(2));
        client.ReadFailure = id => id == 2 ? new VssServiceException(ProviderText) : null;

        WorkItemReportAccessException error = await Assert.ThrowsAsync<WorkItemReportAccessException>(() =>
            Reports(client).GenerateReportAsync(1, CancellationToken.None));

        Assert.DoesNotContain(ProviderText, error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Reports a provider failure of the report in the connector's own words, without the provider's text.
    /// A provider timeout is such a failure, not a cancellation, because the caller did not cancel.
    /// </summary>
    [Theory]
    [InlineData("unauthorized", "rejected the configured credentials")]
    [InlineData("forbidden", "lacks permission")]
    [InlineData("unavailable", "Could not communicate")]
    [InlineData("timeout", "Could not communicate")]
    public async Task Report_ProviderFailure_ReportsTheConnectorsWordsWithoutProviderText(string refusal, string expected)
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1);
        Exception failure = refusal switch
        {
            "unauthorized" => new VssUnauthorizedException(ProviderText),
            "forbidden" => new VssServiceResponseException(HttpStatusCode.Forbidden, ProviderText, null!),
            "timeout" => new OperationCanceledException(ProviderText),
            _ => new VssServiceException(ProviderText)
        };
        client.ReadFailure = _ => failure;

        WorkItemReportAccessException error = await Assert.ThrowsAsync<WorkItemReportAccessException>(() =>
            Reports(client).GenerateReportAsync(1, CancellationToken.None));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain(ProviderText, error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Lets a programming error of the report surface unchanged instead of calling it a provider failure.
    /// </summary>
    [Fact]
    public async Task Report_ProgrammingError_IsNotDisguisedAsAProviderFailure()
    {
        using var client = new WorkItemClient();
        var bug = new InvalidOperationException("Bug");
        client.ReadFailure = _ => bug;

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Reports(client).GenerateReportAsync(1, CancellationToken.None));

        Assert.Same(bug, error);
    }

    /// <summary>
    /// Reports an answer that cannot be read as malformed data, where it used to end in a missing key, a format
    /// error or an endless read: a missing type, a link or attachment that cannot be read, broken steps, a
    /// reference to something that is no shared steps, an answer that omits or repeats a work item, and a
    /// discussion without pages or with a page that repeats.
    /// </summary>
    [Theory]
    [InlineData("type")]
    [InlineData("link")]
    [InlineData("attachment")]
    [InlineData("attachment-name")]
    [InlineData("steps")]
    [InlineData("reference")]
    [InlineData("shared-type")]
    [InlineData("omitted")]
    [InlineData("repeated")]
    [InlineData("list")]
    [InlineData("comments")]
    [InlineData("continuation")]
    public async Task Report_MalformedProviderAnswer_ReportsMalformedData(string defect)
    {
        using var client = new WorkItemClient();
        client.Items[1] = defect is "steps" or "reference" or "shared-type" ? TestCase(1) : Item(1);
        client.Items[8] = defect == "shared-type" ? Item(8) : SharedSteps();
        switch (defect)
        {
            case "type":
                client.Items[1].Fields.Remove("System.WorkItemType");
                break;
            case "link":
                client.Items[1].Relations.Add(new WorkItemRelation { Rel = "System.LinkTypes.Related", Url = "https://dev.azure.com/example/_apis/wit/workItems/next" });
                break;
            case "attachment":
                client.Items[1].Relations.Add(new WorkItemRelation
                {
                    Rel = "AttachedFile",
                    Url = "https://dev.azure.com/example/_apis/wit/attachments/not-an-id",
                    Attributes = new Dictionary<string, object> { ["name"] = "spec.txt" }
                });
                break;
            case "attachment-name":
                client.Items[1].Relations.Add(new WorkItemRelation
                {
                    Rel = "AttachedFile",
                    Url = "https://dev.azure.com/example/_apis/wit/attachments/11111111-1111-1111-1111-111111111111"
                });
                break;
            case "steps":
                client.Items[1].Fields["Microsoft.VSTS.TCM.Steps"] = "<steps><step>";
                break;
            case "reference":
                client.Items[1].Fields["Microsoft.VSTS.TCM.Steps"] = "<steps><compref /></steps>";
                break;
            case "omitted":
                client.Answer = _ => [];
                break;
            case "repeated":
                client.Answer = _ => [client.Items[1], client.Items[1]];
                break;
            case "list":
                client.Answer = _ => null!;
                break;
            case "comments":
                client.ReadComments = (_, _) => null!;
                break;
            case "continuation":
                client.ReadComments = (_, _) => new CommentList { Comments = [], ContinuationToken = "same" };
                break;
        }

        WorkItemReportAccessException error = await Assert.ThrowsAsync<WorkItemReportAccessException>(() =>
            Reports(client).GenerateReportAsync(1, CancellationToken.None));

        Assert.Contains("malformed", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Renders single-line fields as table rows with escaped bars, multi-line fields as sections and
    /// multi-line steps inside their numbered item, with CRLF only.
    /// </summary>
    [Fact]
    public async Task Report_RendersFieldsAndStepsWithCrLf()
    {
        using var client = new WorkItemClient();
        client.Items[5] = Item(5, "Test Case");
        client.Items[5].Fields["System.Description"] = "<p>First</p><p>Second</p>";
        client.Items[5].Fields["Custom.Note"] = "A | B";
        client.Items[5].Fields["Microsoft.VSTS.TCM.Steps"] =
            "<steps><step><parameterizedString>Act\nAgain</parameterizedString><parameterizedString>Done</parameterizedString></step></steps>";

        string markdown = (await Reports(client).GenerateReportAsync(5, CancellationToken.None)).Markdown;

        Assert.Contains("First\r\nSecond", markdown, StringComparison.Ordinal);
        Assert.Contains("| Note | A \\| B |", markdown, StringComparison.Ordinal);
        Assert.Contains("1. Act\r\n   Again\r\n   Expected: Done", markdown, StringComparison.Ordinal);
        AssertCrLf(markdown);
    }

    /// <summary>
    /// Pins the heading, the field table and a field section character for character. The title, state and
    /// assignee are shown once, not again as fields.
    /// </summary>
    [Fact]
    public async Task Report_HeadingAndFieldTable_HaveOneExactForm()
    {
        using var client = new WorkItemClient();
        client.Items[5] = Item(5, "Test Case");
        client.Items[5].Fields["System.Title"] = "Title";
        client.Items[5].Fields["System.AssignedTo"] = new IdentityRef { DisplayName = "Reviewer" };
        client.Items[5].Fields["Custom.Note"] = "A | B";
        client.Items[5].Fields["System.Description"] = "<p>First</p><p>Second</p>";

        string markdown = (await Reports(client).GenerateReportAsync(5, CancellationToken.None)).Markdown;

        Assert.Equal(
            "# Test Case 5: Title\r\n\r\n| | |\r\n| - | - |\r\n| State | Active |\r\n| Assigned to | Reviewer |\r\n| Note | A \\| B |\r\n"
            + "| TeamProject | Project |\r\n\r\n## Description\r\n\r\nFirst\r\nSecond\r\n\r\n",
            markdown);
    }

    /// <summary>
    /// Pins that tag stripping applies to HTML values only.
    /// </summary>
    [Theory]
    [InlineData("Returns List<string> for every caller")]
    [InlineData("Fails when a < b and b > c")]
    public async Task Report_PlainTextWithAngleBrackets_KeepsTheText(string note)
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1);
        client.Items[1].Fields["Custom.Note"] = note;

        string markdown = (await Reports(client).GenerateReportAsync(1, CancellationToken.None)).Markdown;

        Assert.Contains(note, markdown, StringComparison.Ordinal);
    }

    /// <summary>
    /// Keeps text from Azure DevOps from changing the structure of the report: a title with a line break stays
    /// one heading, a body line cannot open a heading, and a file name cannot end its link.
    /// </summary>
    [Fact]
    public async Task Report_ProviderText_CannotChangeTheStructureOfTheReport()
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1, "Task", new WorkItemRelation
        {
            Rel = "AttachedFile",
            Url = "https://dev.azure.com/example/_apis/wit/attachments/11111111-1111-1111-1111-111111111111?fileName=a(b).txt",
            Attributes = new Dictionary<string, object> { ["name"] = "a](https://evil.example)[b.txt" }
        });
        client.Items[1].Fields["System.Title"] = "Title\n# Injected heading";
        client.Items[1].Fields["System.Description"] = "First line\n# Not a heading\nText\n===\nLast";
        client.ReadComments = (_, _) => new CommentList
        {
            Comments = [new Comment { Id = 1, Text = "# Not a heading either", CreatedBy = new IdentityRef { DisplayName = "Author\n## Injected" }, CreatedDate = DateTime.UnixEpoch }]
        };

        string markdown = (await Reports(client).GenerateReportAsync(1, CancellationToken.None)).Markdown;

        Assert.Equal(new[] { "# Task 1: Title # Injected heading", "## Description", "## Attachments", "## Comments" },
            Regex.Matches(markdown, @"(?m)^#{1,6} [^\r\n]*").Select(match => match.Value));
        Assert.Contains("First line\r\n\\# Not a heading\r\nText\r\n\\===\r\nLast", markdown, StringComparison.Ordinal);
        Assert.Contains("- [a\\](https://evil.example)\\[b.txt](https://dev.azure.com/example/_apis/wit/attachments/11111111-1111-1111-1111-111111111111?fileName=a%28b%29.txt)", markdown, StringComparison.Ordinal);
        Assert.Contains("**Author ## Injected**, 1970-01-01 00:00", markdown, StringComparison.Ordinal);
        Assert.Contains("\\# Not a heading either", markdown, StringComparison.Ordinal);
    }

    /// <summary>
    /// Shows the discussion of linked work items too, and an author Azure DevOps does not name as Unknown.
    /// </summary>
    [Fact]
    public async Task Report_ShowsTheDiscussionOfLinkedWorkItems()
    {
        using var client = new WorkItemClient();
        client.Items[1] = Item(1, "Task", Link(2));
        client.Items[2] = Item(2);
        client.ReadComments = (id, _) => new CommentList
        {
            Comments = id == 2 ? [new Comment { Id = 9, Text = "<p>Linked remark</p>", CreatedDate = new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Unspecified) }] : []
        };

        string markdown = (await Reports(client).GenerateReportAsync(1, CancellationToken.None)).Markdown;

        Assert.Contains("#### Comments\r\n\r\n**Unknown**, 2026-11-05 10:00\r\n\r\nLinked remark", markdown, StringComparison.Ordinal);
    }

    private static IWorkItemReportService Reports(WorkItemClient client) => AdoConnector.Create(
        _ => ValueTask.FromResult<Uri?>(new Uri("https://dev.azure.com/example")), () => "test-token",
        createConnection: (_, _) => new AdoTestConnection(client)).WorkItems;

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

    private static void AssertCrLf(string text) => Assert.DoesNotMatch(@"(?<!\r)\n|\r(?!\n)", text);

    /// <summary>
    /// Answers work item and discussion requests from a dictionary of work items and records every request.
    /// </summary>
    private sealed class WorkItemClient() : WorkItemTrackingHttpClient(new Uri("https://dev.azure.com/example"), new VssBasicCredential("", "test"))
    {
        internal Dictionary<int, WorkItem> Items { get; } = [];
        internal List<(int[] Ids, WorkItemExpand? Expand)> Requests { get; } = [];
        internal List<(int Id, string? Continuation)> CommentRequests { get; } = [];
        internal CancellationToken Signal { get; set; }
        internal Action? AfterRead { get; set; }
        internal Func<int, Exception?>? ReadFailure { get; set; }

        /// <summary>
        /// Replaces the answer to a work item request, for answers in a shape that cannot be read.
        /// </summary>
        internal Func<int[], List<WorkItem>>? Answer { get; set; }

        /// <summary>
        /// Replaces the discussion: by default work item 1 has two comments on two pages, the others have none.
        /// </summary>
        internal Func<int, string?, CommentList>? ReadComments { get; set; }

        public override Task<List<WorkItem>> GetWorkItemsAsync(IEnumerable<int> ids, IEnumerable<string>? fields = null,
            DateTime? asOf = null, WorkItemExpand? expand = null, WorkItemErrorPolicy? errorPolicy = null,
            object? userState = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal(Signal, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            int[] batch = ids.ToArray();
            Assert.InRange(batch.Length, 1, 200);
            Requests.Add((batch, expand));
            foreach (int id in batch)
            {
                if (ReadFailure?.Invoke(id) is { } failure)
                {
                    throw failure;
                }
            }

            List<WorkItem> items = Answer is not null ? Answer(batch) : batch.Reverse().Select(id => Items[id]).ToList();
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
            Assert.InRange(CommentRequests.Count(request => request.Id == workItemId), 1, 3);
            if (ReadComments is not null)
            {
                return Task.FromResult(ReadComments(workItemId, continuationToken));
            }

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
