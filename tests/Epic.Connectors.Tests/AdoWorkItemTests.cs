using System.Net;
using System.Text.RegularExpressions;
using Epic.Connectors.Ado;
using Epic.Testing;
using Epic.Workspace.Contracts.WorkItems;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi.Models;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the work item report: which work items it reads (one hop, bounded batches, shared steps), what its
/// Markdown looks like and how it fails.
/// </summary>
[Property("Requirement", "ado-related-work-items")]
public sealed class AdoWorkItemTests : IDisposable
{
    private const string ProviderText = "provider-detail-that-must-stay-inside";
    private readonly WorkItemClient _client = new();
    private IWorkItemReportService Sut => Reports(_client);

    public void Dispose() => _client.Dispose();

    /// <summary>
    /// Supplies the dossier template character for character with CRLF, and instructions that name no index
    /// tool.
    /// </summary>
    [Test, Property("Requirement", "ado-work-item-index-document")]
    public async Task Report_SuppliesTheDossierFormatOfTheAdoSource()
    {
        // Arrange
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
        _client.Items[1] = Item(1);

        // Act
        WorkItemReportDto report = await Sut.GenerateReportAsync(1, CancellationToken.None);

        // Assert
        await Assert.That(report.DossierTemplate).IsEqualTo(expectedTemplate.ReplaceLineEndings("\r\n"));
        await Assert.That(report.Instructions).Contains("Sourced?", StringComparison.Ordinal);
        await Assert.That(report.Instructions).Contains("Do not invent", StringComparison.Ordinal);
        await Assert.That(report.Instructions).DoesNotContain("index_", StringComparison.Ordinal);
        await AssertCrLf(report.DossierTemplate);
    }

    /// <summary>
    /// Reads the root with its direct links only, expands the linked test case with its shared steps and
    /// renders all of it as one report.
    /// </summary>
    [Test]
    public async Task Report_StopsAfterOneHopAndExpandsDirectTestCases()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _client.Signal = cancellation.Token;
        _client.Items[1] = Item(1, "User Story", Link(2), Link(6, "System.LinkTypes.Hierarchy-Reverse"),
            Link(7, "System.LinkTypes.Related"), Link(3, "Microsoft.VSTS.Common.TestedBy-Forward"),
            Link(9, "Microsoft.VSTS.TestCase.SharedStepReferencedBy-Forward"), Link(10, "Microsoft.VSTS.TestCase.SharedStepReferencedBy-Reverse"),
            Link(11, "Microsoft.VSTS.TestCase.SharedParameterReferencedBy-Forward"), Link(12, "Microsoft.VSTS.TestCase.SharedParameterReferencedBy-Reverse"), new WorkItemRelation
            {
                Rel = "AttachedFile",
                Url = "https://dev.azure.com/example/_apis/wit/attachments/11111111-1111-1111-1111-111111111111",
                Attributes = new Dictionary<string, object> { ["name"] = "spec.txt" }
            }, new WorkItemRelation { Rel = "Hyperlink", Url = "https://dev.azure.com/example/_apis/wit/workItems/99" },
            new WorkItemRelation { Rel = "System.LinkTypes.Related", Url = "https://dev.azure.com/foreign/_apis/wit/workItems/99" },
            new WorkItemRelation { Rel = "Microsoft.VSTS.TestCase.SharedParameterReferencedBy-Forward", Url = "https://dev.azure.com/foreign/_apis/wit/workItems/99" });
        _client.Items[1].Fields["System.AssignedTo"] = new IdentityRef { DisplayName = "Reviewer" };
        _client.Items[1].Fields["System.Description"] = "<p>First paragraph</p><p>Second | paragraph</p>";
        _client.Items[1].Fields["System.CreatedDate"] = new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc);
        _client.Items[2] = Item(2, "Task", Link(4), Link(7, "System.LinkTypes.Related"));
        _client.Items[3] = TestCase(3, Link(1, "Microsoft.VSTS.Common.TestedBy-Reverse"));
        _client.Items[4] = Item(4);
        _client.Items[5] = TestCase(5);
        _client.Items[6] = Item(6, "Feature", Link(1), Link(5, "Microsoft.VSTS.Common.TestedBy-Forward"));
        _client.Items[7] = Item(7, "Bug", Link(1, "System.LinkTypes.Related"));
        _client.Items[9] = Item(9, "Shared Steps");
        _client.Items[10] = Item(10, "Shared Steps");
        _client.Items[11] = Item(11, "Shared Parameter");
        _client.Items[12] = Item(12, "Shared Parameter");
        _client.Items[8] = SharedSteps();

        // Act
        WorkItemReportDto report = await Sut.GenerateReportAsync(1, cancellation.Token);

        // Assert
        await Assert.That(report.WorkItemId).IsEqualTo(1);
        await Assert.That(report.Title).IsEqualTo("Item 1");
        await Assert.That(report.SourceUrl).IsEqualTo("https://dev.azure.com/example/Project/_workitems/edit/1");
        await Assert.That(_client.Requests.Select(request => request.Ids)).IsEquivalentTo(new[] { new[] { 1 }, [2, 6, 7, 3, 9, 10, 11, 12], [8] }, CollectionOrdering.Matching);
        await Assert.That(_client.Requests.Select(request => request.Expand)).IsEquivalentTo(new WorkItemExpand?[] { WorkItemExpand.Relations, WorkItemExpand.Relations, WorkItemExpand.None }, CollectionOrdering.Matching);
        await Assert.That(_client.CommentRequests.Where(request => request.Continuation is null).Select(request => request.Id).Order()).IsEquivalentTo(new[] { 1, 2, 3, 6, 7, 9, 10, 11, 12 }, CollectionOrdering.Matching);

        string markdown = report.Markdown;
        await Assert.That(markdown).StartsWith("# User Story 1: Item 1\r\n", StringComparison.Ordinal);
        await Assert.That(Regex.Matches(markdown, @"(?m)^#{1,6} ((User Story|Task|Feature|Bug|Test Case) \d+):").Select(match => match.Groups[1].Value)).IsEquivalentTo(new[] { "User Story 1", "Task 2", "Feature 6", "Bug 7", "Test Case 3" }, CollectionOrdering.Matching);
        await Assert.That(markdown).Contains("| Assigned to | Reviewer |", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("| CreatedDate | 2026-11-05T10:00:00.0000000Z |", StringComparison.Ordinal);
        await Assert.That(markdown.IndexOf("## Children", StringComparison.Ordinal) < markdown.IndexOf("## Related", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markdown).Contains("### Test Case 3: Item 3", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("1. Open page", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("Expected: Page loads", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("2. Sign in", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("Shared steps: 8", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("Shared Steps 9: Item 9", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("Shared Steps 10: Item 10", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("Shared Parameter 11: Item 11", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("Shared Parameter 12: Item 12", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("[spec.txt](https://dev.azure.com/example/_apis/wit/attachments/", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("First paragraph\r\nSecond | paragraph", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("**Author**, 2026-11-05 10:00", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("First comment", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("Second comment", StringComparison.Ordinal);
        await Assert.That(markdown).DoesNotContain("parameterizedString", StringComparison.Ordinal);
        await Assert.That(markdown).DoesNotContain("Open pagePage loads", StringComparison.Ordinal);
        await Assert.That(markdown).DoesNotContain("Item 4", StringComparison.Ordinal);
        await Assert.That(markdown).DoesNotContain("Item 5", StringComparison.Ordinal);
        await AssertCrLf(markdown);
    }

    /// <summary>
    /// Expands shared steps when the root itself is a test case.
    /// </summary>
    [Test]
    public async Task Report_TestCaseRootExpandsSharedSteps()
    {
        // Arrange
        _client.Items[5] = TestCase(5);
        _client.Items[8] = SharedSteps();

        // Act
        string markdown = (await Sut.GenerateReportAsync(5, CancellationToken.None)).Markdown;

        // Assert
        await Assert.That(markdown).StartsWith("# Test Case 5: Item 5\r\n", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("Expected: Signed in", StringComparison.Ordinal);
        await Assert.That(markdown).DoesNotContain("| Steps |", StringComparison.Ordinal);
        await AssertCrLf(markdown);
    }

    /// <summary>
    /// Keeps the steps that follow a shared steps reference. Azure DevOps nests them inside the reference, so
    /// they are read in document order at any depth.
    /// </summary>
    [Test]
    public async Task Report_StepsNestedInASharedStepsReference_AreKeptInExecutionOrder()
    {
        // Arrange
        _client.Items[5] = Item(5, "Test Case");
        _client.Items[5].Fields["Microsoft.VSTS.TCM.Steps"] = "<steps id=\"0\" last=\"4\"><step id=\"2\" type=\"ActionStep\">" +
            "<parameterizedString>First</parameterizedString><parameterizedString/><description/></step>" +
            "<compref id=\"3\" ref=\"8\"><step id=\"4\" type=\"ValidateStep\"><parameterizedString>Last</parameterizedString>" +
            "<parameterizedString>Done</parameterizedString><description/></step></compref></steps>";
        _client.Items[8] = SharedSteps();

        // Act
        string markdown = (await Sut.GenerateReportAsync(5, CancellationToken.None)).Markdown;

        // Assert
        await Assert.That(markdown).Contains("1. First\r\n2. Sign in\r\n   Expected: Signed in\r\n   Shared steps: 8\r\n3. Last\r\n   Expected: Done\r\n", StringComparison.Ordinal);
    }

    /// <summary>
    /// Makes exactly one work item request for a root without links.
    /// </summary>
    [Test]
    public async Task Report_UnlinkedRootMakesOneWorkItemRequest()
    {
        // Arrange
        _client.Items[1] = Item(1);

        // Act
        string markdown = (await Sut.GenerateReportAsync(1, CancellationToken.None)).Markdown;

        // Assert
        await Assert.That(_client.Requests).HasSingleItem();
        await Assert.That(markdown).DoesNotContain("## Children", StringComparison.Ordinal);
        await Assert.That(markdown).DoesNotContain("## Related", StringComparison.Ordinal);
    }

    /// <summary>
    /// Fetches 405 linked items in batches of at most 200 and reads the discussion of each item once.
    /// </summary>
    [Test]
    public async Task Report_MoreThanTwoHundredLinksUsesBoundedBatches()
    {
        // Arrange
        _client.Items[1] = Item(1, "User Story", Enumerable.Range(2, 405).Select(id => Link(id)).ToArray());
        foreach (int id in Enumerable.Range(2, 405))
        {
            _client.Items[id] = Item(id, "Task", Link(1, "System.LinkTypes.Hierarchy-Reverse"));
        }

        string markdown = (await Sut.GenerateReportAsync(1, CancellationToken.None)).Markdown;

        // Act
        var actual = Regex.Matches(markdown, @"(?m)^### Task \d+:").Count;

        // Assert
        await Assert.That(actual).IsEqualTo(405);
        await Assert.That(_client.Requests.Select(request => request.Ids.Length)).IsEquivalentTo(new[] { 1, 200, 200, 5 }, CollectionOrdering.Matching);
        foreach ((int[] Ids, WorkItemExpand? Expand) request in _client.Requests)
        {
            await Assert.That(request.Expand).IsEqualTo(WorkItemExpand.Relations);
        }
        await Assert.That(_client.CommentRequests.Where(request => request.Continuation is null).Select(request => request.Id).Order()).IsEquivalentTo(Enumerable.Range(1, 406), CollectionOrdering.Matching);
    }

    /// <summary>
    /// Follows links for one hop: a work item behind a linked work item is not read.
    /// </summary>
    [Test]
    public async Task Report_FollowsLinksForOneHopOnly()
    {
        // Arrange
        for (int id = 1; id <= 4; id++)
        {
            _client.Items[id] = Item(id, "Task", Link(id + 1));
        }

        string markdown = (await Sut.GenerateReportAsync(1, CancellationToken.None)).Markdown;

        // Act
        IEnumerable<int> actual = _client.Requests.SelectMany(request => request.Ids);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { 1, 2 }, CollectionOrdering.Matching);
        await Assert.That(markdown).DoesNotContain("Item 3", StringComparison.Ordinal);
    }

    /// <summary>
    /// Shows a work item that is linked as a child and in another way once, as a child.
    /// </summary>
    [Test]
    public async Task Report_WorkItemLinkedTwice_AppearsOnceAsAChild()
    {
        // Arrange
        _client.Items[1] = Item(1, "Task", Link(2, "System.LinkTypes.Related"), Link(2), Link(1, "System.LinkTypes.Related"));
        _client.Items[2] = Item(2);

        // Act
        string markdown = (await Sut.GenerateReportAsync(1, CancellationToken.None)).Markdown;

        // Assert
        await Assert.That(_client.Requests.Select(request => request.Ids)).IsEquivalentTo(new[] { new[] { 1 }, [2] }, CollectionOrdering.Matching);
        await Assert.That(markdown).Contains("## Children", StringComparison.Ordinal);
        await Assert.That(markdown).DoesNotContain("## Related", StringComparison.Ordinal);
        await Assert.That(Regex.Matches(markdown, @"(?m)^### Task 2:")).HasSingleItem();
    }

    /// <summary>
    /// Rejects a root id of zero or below before any request.
    /// </summary>
    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task Report_InvalidRootFailsBeforeProviderAccess(int id)
    {
        // Arrange

        // Act
        Func<Task> act = () => Sut.GenerateReportAsync(id, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentOutOfRangeException>();

        await Assert.That(_client.Requests).IsEmpty();
    }

    /// <summary>
    /// Sends nothing for a call that is already cancelled.
    /// </summary>
    [Test]
    public async Task Report_PreCanceledCallAvoidsProviderAccess()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        Func<Task> act = () => Sut.GenerateReportAsync(1, cancellation.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();

        await Assert.That(_client.Requests).IsEmpty();
    }

    /// <summary>
    /// Surfaces the caller's own token when the caller cancels while the provider is read. The next batch is
    /// not sent.
    /// </summary>
    [Test]
    public async Task Report_CancelledByTheCaller_SurfacesTheCallersToken()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _client.Signal = cancellation.Token;
        _client.Items[1] = Item(1, "Task", Link(2));
        _client.AfterRead = cancellation.Cancel;

        // Act
        Func<Task> act = () =>
            Sut.GenerateReportAsync(1, cancellation.Token);

        // Assert
        OperationCanceledException error = (await Assert.That(act).Throws<OperationCanceledException>())!;

        await Assert.That(error.CancellationToken).IsEqualTo(cancellation.Token);
        await Assert.That(_client.Requests).HasSingleItem();
    }

    /// <summary>
    /// Fails the whole report when a linked item cannot be read. There is no partial report.
    /// </summary>
    [Test]
    public async Task Report_InaccessibleLinkedItem_FailsTheWholeReport()
    {
        // Arrange
        _client.Items[1] = Item(1, "Task", Link(2));
        _client.ReadFailure = id => id == 2 ? new VssServiceException(ProviderText) : null;

        // Act
        Func<Task> act = () =>
            Sut.GenerateReportAsync(1, CancellationToken.None);

        // Assert
        WorkItemReportAccessException error = (await Assert.That(act).ThrowsExactly<WorkItemReportAccessException>())!;

        await Assert.That(error.ToString()).DoesNotContain(ProviderText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Reports a provider failure of the report in the connector's own words, without the provider's text.
    /// A provider timeout is such a failure, not a cancellation, because the caller did not cancel.
    /// </summary>
    [Test]
    [Arguments("unauthorized", "rejected the configured credentials")]
    [Arguments("forbidden", "lacks permission")]
    [Arguments("unavailable", "Could not communicate")]
    [Arguments("timeout", "Could not communicate")]
    public async Task Report_ProviderFailure_ReportsTheConnectorsWordsWithoutProviderText(string refusal, string expected)
    {
        // Arrange
        _client.Items[1] = Item(1);
        Exception failure = refusal switch
        {
            "unauthorized" => new VssUnauthorizedException(ProviderText),
            "forbidden" => new VssServiceResponseException(HttpStatusCode.Forbidden, ProviderText, null!),
            "timeout" => new OperationCanceledException(ProviderText),
            _ => new VssServiceException(ProviderText)
        };
        _client.ReadFailure = _ => failure;

        // Act
        Func<Task> act = () =>
            Sut.GenerateReportAsync(1, CancellationToken.None);

        // Assert
        WorkItemReportAccessException error = (await Assert.That(act).ThrowsExactly<WorkItemReportAccessException>())!;

        await Assert.That(error.Message).Contains(expected, StringComparison.Ordinal);
        await Assert.That(error.InnerException).IsNull();
        await Assert.That(error.ToString()).DoesNotContain(ProviderText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Lets a programming error of the report surface unchanged instead of calling it a provider failure.
    /// </summary>
    [Test]
    public async Task Report_ProgrammingError_IsNotDisguisedAsAProviderFailure()
    {
        // Arrange
        var bug = new InvalidOperationException("Bug");
        _client.ReadFailure = _ => bug;

        // Act
        Func<Task> act = () =>
            Sut.GenerateReportAsync(1, CancellationToken.None);

        // Assert
        InvalidOperationException error = (await Assert.That(act).ThrowsExactly<InvalidOperationException>())!;

        await Assert.That(error).IsSameReferenceAs(bug);
    }

    /// <summary>
    /// Reports an answer that cannot be read as malformed data, where it used to end in a missing key, a format
    /// error or an endless read: a missing type, a link or attachment that cannot be read, broken steps, a
    /// reference to something that is no shared steps, an answer that omits or repeats a work item, and a
    /// discussion without pages.
    /// </summary>
    [Test]
    [Arguments("type")]
    [Arguments("link")]
    [Arguments("attachment")]
    [Arguments("attachment-name")]
    [Arguments("steps")]
    [Arguments("reference")]
    [Arguments("shared-type")]
    [Arguments("omitted")]
    [Arguments("repeated")]
    [Arguments("list")]
    [Arguments("comments")]
    public async Task Report_MalformedProviderAnswer_ReportsMalformedData(string defect)
    {
        // Arrange
        _client.Items[1] = defect is "steps" or "reference" or "shared-type" ? TestCase(1) : Item(1);
        _client.Items[8] = defect == "shared-type" ? Item(8) : SharedSteps();
        switch (defect)
        {
            case "type":
                _client.Items[1].Fields.Remove("System.WorkItemType");
                break;
            case "link":
                _client.Items[1].Relations.Add(new WorkItemRelation { Rel = "System.LinkTypes.Related", Url = "https://dev.azure.com/example/_apis/wit/workItems/next" });
                break;
            case "attachment":
                _client.Items[1].Relations.Add(new WorkItemRelation
                {
                    Rel = "AttachedFile",
                    Url = "https://dev.azure.com/example/_apis/wit/attachments/not-an-id",
                    Attributes = new Dictionary<string, object> { ["name"] = "spec.txt" }
                });
                break;
            case "attachment-name":
                _client.Items[1].Relations.Add(new WorkItemRelation
                {
                    Rel = "AttachedFile",
                    Url = "https://dev.azure.com/example/_apis/wit/attachments/11111111-1111-1111-1111-111111111111"
                });
                break;
            case "steps":
                _client.Items[1].Fields["Microsoft.VSTS.TCM.Steps"] = "<steps><step>";
                break;
            case "reference":
                _client.Items[1].Fields["Microsoft.VSTS.TCM.Steps"] = "<steps><compref /></steps>";
                break;
            case "omitted":
                _client.Answer = _ => [];
                break;
            case "repeated":
                _client.Answer = _ => [_client.Items[1], _client.Items[1]];
                break;
            case "list":
                _client.Answer = _ => null!;
                break;
            case "comments":
                _client.ReadComments = (_, _) => null!;
                break;
        }

        // Act
        Func<Task> act = () =>
            Sut.GenerateReportAsync(1, CancellationToken.None);

        // Assert
        WorkItemReportAccessException error = (await Assert.That(act).ThrowsExactly<WorkItemReportAccessException>())!;

        await Assert.That(error.Message).Contains("malformed", StringComparison.Ordinal);
    }

    /// <summary>
    /// Stops discussion reads when a continuation repeats, including after an intervening page.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Report_RepeatedCommentContinuation_ReportsMalformedData(bool interveningPage)
    {
        _client.Items[1] = Item(1);
        var pages = new Queue<(string? Request, string Next)>();
        pages.Enqueue((null, "first"));
        if (interveningPage)
        {
            pages.Enqueue(("first", "second"));
        }
        pages.Enqueue((interveningPage ? "second" : "first", "first"));
        _client.ReadComments = (id, token) =>
        {
            if (!pages.TryDequeue(out (string? Request, string Next) page) || id != 1 || token != page.Request)
            {
                throw new InvalidOperationException("Unexpected comment page request.");
            }

            return new CommentList { Comments = [], ContinuationToken = page.Next };
        };

        Func<Task> act = () => Sut.GenerateReportAsync(1, CancellationToken.None);

        WorkItemReportAccessException error = (await Assert.That(act).ThrowsExactly<WorkItemReportAccessException>())!;
        await Assert.That(error.Message).Contains("malformed", StringComparison.Ordinal);
        await Assert.That(pages).IsEmpty();
    }

    /// <summary>
    /// Renders single-line fields as table rows with escaped bars, multi-line fields as sections and
    /// multi-line steps inside their numbered item, with CRLF only.
    /// </summary>
    [Test]
    public async Task Report_RendersFieldsAndStepsWithCrLf()
    {
        // Arrange
        _client.Items[5] = Item(5, "Test Case");
        _client.Items[5].Fields["System.Description"] = "<p>First</p><p>Second</p>";
        _client.Items[5].Fields["Custom.Note"] = "A | B";
        _client.Items[5].Fields["Microsoft.VSTS.TCM.Steps"] =
            "<steps><step><parameterizedString>Act\nAgain</parameterizedString><parameterizedString>Done</parameterizedString></step></steps>";

        // Act
        string markdown = (await Sut.GenerateReportAsync(5, CancellationToken.None)).Markdown;

        // Assert
        await Assert.That(markdown).Contains("First\r\nSecond", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("| Note | A \\| B |", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("1. Act\r\n   Again\r\n   Expected: Done", StringComparison.Ordinal);
        await AssertCrLf(markdown);
    }

    /// <summary>
    /// Pins the heading, the field table and a field section character for character. The title, state and
    /// assignee are shown once, not again as fields.
    /// </summary>
    [Test]
    public async Task Report_HeadingAndFieldTable_HaveOneExactForm()
    {
        // Arrange
        _client.Items[5] = Item(5, "Test Case");
        _client.Items[5].Fields["System.Title"] = "Title";
        _client.Items[5].Fields["System.AssignedTo"] = new IdentityRef { DisplayName = "Reviewer" };
        _client.Items[5].Fields["Custom.Note"] = "A | B";
        _client.Items[5].Fields["System.Description"] = "<p>First</p><p>Second</p>";

        // Act
        string markdown = (await Sut.GenerateReportAsync(5, CancellationToken.None)).Markdown;

        // Assert
        await Assert.That(markdown).IsEqualTo("# Test Case 5: Title\r\n\r\n| | |\r\n| - | - |\r\n| State | Active |\r\n| Assigned to | Reviewer |\r\n| Note | A \\| B |\r\n"
            + "| TeamProject | Project |\r\n\r\n## Description\r\n\r\nFirst\r\nSecond\r\n\r\n");
    }

    /// <summary>
    /// Pins that tag stripping applies to HTML values only.
    /// </summary>
    [Test]
    [Arguments("Returns List<string> for every caller")]
    [Arguments("Fails when a < b and b > c")]
    public async Task Report_PlainTextWithAngleBrackets_KeepsTheText(string note)
    {
        // Arrange
        _client.Items[1] = Item(1);
        _client.Items[1].Fields["Custom.Note"] = note;

        // Act
        string markdown = (await Sut.GenerateReportAsync(1, CancellationToken.None)).Markdown;

        // Assert
        await Assert.That(markdown).Contains(note, StringComparison.Ordinal);
    }

    /// <summary>
    /// Keeps text from Azure DevOps from changing the structure of the report: a title with a line break stays
    /// one heading, a body line cannot open a heading, and a file name cannot end its link.
    /// </summary>
    [Test]
    public async Task Report_ProviderText_CannotChangeTheStructureOfTheReport()
    {
        // Arrange
        _client.Items[1] = Item(1, "Task", new WorkItemRelation
        {
            Rel = "AttachedFile",
            Url = "https://dev.azure.com/example/_apis/wit/attachments/11111111-1111-1111-1111-111111111111?fileName=a(b).txt",
            Attributes = new Dictionary<string, object> { ["name"] = "a](https://evil.example)[b.txt" }
        });
        _client.Items[1].Fields["System.Title"] = "Title\n# Injected heading";
        _client.Items[1].Fields["System.Description"] = "First line\n# Not a heading\nText\n===\nLast";
        _client.ReadComments = (_, _) => new CommentList
        {
            Comments = [new Comment { Id = 1, Text = "# Not a heading either", CreatedBy = new IdentityRef { DisplayName = "Author\n## Injected" }, CreatedDate = DateTime.UnixEpoch }]
        };

        string markdown = (await Sut.GenerateReportAsync(1, CancellationToken.None)).Markdown;

        // Act
        IEnumerable<string> actual = Regex.Matches(markdown, @"(?m)^#{1,6} [^\r\n]*").Select(match => match.Value);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "# Task 1: Title # Injected heading", "## Description", "## Attachments", "## Comments" }, CollectionOrdering.Matching);
        await Assert.That(markdown).Contains("First line\r\n\\# Not a heading\r\nText\r\n\\===\r\nLast", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("- [a\\](https://evil.example)\\[b.txt](https://dev.azure.com/example/_apis/wit/attachments/11111111-1111-1111-1111-111111111111?fileName=a%28b%29.txt)", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("**Author ## Injected**, 1970-01-01 00:00", StringComparison.Ordinal);
        await Assert.That(markdown).Contains("\\# Not a heading either", StringComparison.Ordinal);
    }

    /// <summary>
    /// Shows the discussion of linked work items too, and an author Azure DevOps does not name as Unknown.
    /// </summary>
    [Test]
    public async Task Report_ShowsTheDiscussionOfLinkedWorkItems()
    {
        // Arrange
        _client.Items[1] = Item(1, "Task", Link(2));
        _client.Items[2] = Item(2);
        _client.ReadComments = (id, _) => new CommentList
        {
            Comments = id == 2 ? [new Comment { Id = 9, Text = "<p>Linked remark</p>", CreatedDate = new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Unspecified) }] : []
        };

        // Act
        string markdown = (await Sut.GenerateReportAsync(1, CancellationToken.None)).Markdown;

        // Assert
        await Assert.That(markdown).Contains("#### Comments\r\n\r\n**Unknown**, 2026-11-05 10:00\r\n\r\nLinked remark", StringComparison.Ordinal);
    }

    private static IWorkItemReportService Reports(WorkItemClient client) => FixedProviderCredentials.CreateAdo(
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

    private static async Task AssertCrLf(string text) => await Assert.That(text).DoesNotMatch(@"(?<!\r)\n|\r(?!\n)");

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

        public override async Task<List<WorkItem>> GetWorkItemsAsync(IEnumerable<int> ids, IEnumerable<string>? fields = null,
            DateTime? asOf = null, WorkItemExpand? expand = null, WorkItemErrorPolicy? errorPolicy = null,
            object? userState = null, CancellationToken cancellationToken = default)
        {
            await Assert.That(cancellationToken.CanBeCanceled).IsTrue();
            await Assert.That(cancellationToken.IsCancellationRequested).IsEqualTo(Signal.IsCancellationRequested);
            cancellationToken.ThrowIfCancellationRequested();
            int[] batch = ids.ToArray();
            await Assert.That(batch.Length).IsBetween(1, 200);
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
            return items;
        }

        public override async Task<CommentList> GetCommentsAsync(string project, int workItemId, int? top = null,
            string? continuationToken = null, bool? includeDeleted = null, CommentExpandOptions? expand = null,
            CommentSortOrder? order = null, object? userState = null, CancellationToken cancellationToken = default)
        {
            await Assert.That(cancellationToken.CanBeCanceled).IsTrue();
            await Assert.That(cancellationToken.IsCancellationRequested).IsEqualTo(Signal.IsCancellationRequested);
            await Assert.That(project).IsEqualTo("Project");
            await Assert.That(order).IsEqualTo(CommentSortOrder.Asc);
            cancellationToken.ThrowIfCancellationRequested();
            CommentRequests.Add((workItemId, continuationToken));
            await Assert.That(CommentRequests.Count(request => request.Id == workItemId)).IsBetween(1, 3);
            if (ReadComments is not null)
            {
                return ReadComments(workItemId, continuationToken);
            }

            return workItemId == 1 ? new CommentList
            {
                ContinuationToken = continuationToken is null ? "next" : null,
                Comments = [new Comment
                {
                    Id = continuationToken is null ? 1 : 2, Text = continuationToken is null ? "First comment" : "Second comment",
                    CreatedBy = new IdentityRef { DisplayName = "Author" }, CreatedDate = new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc)
                }]
            } : new CommentList { Comments = [] };
        }
    }
}
