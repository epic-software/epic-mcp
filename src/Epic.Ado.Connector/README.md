# Azure DevOps work item reports

- `IRelatedWorkItemRetriever` and `RelatedWorkItemRetriever` collect report context through the existing work item and test case ports. `AdoConnection.RelatedWorkItems` supplies the connected implementation.
- Follow all work item links reachable from the root, including children, parents, related items and tested-by links. There is no report depth limit. Attachments and hyperlinks are not work items.
- Keep each work item once in a breadth first tree. Repeated links and cycles do not duplicate content. Each requested root retains its own position. The tree records content placement, not every graph edge.
- Read work items in batches of at most 200. Keep all fields, attachment metadata and every page of comments in ascending order. Attachment content is not downloaded.
- Expand every Test Case in the tree, including a Test Case root, through `ITestCaseRetriever`. Keep action order, expected results and shared step origins. Omit the raw steps XML from the test case fields used in reports.
- Pass `RelatedWorkItems` to `IMarkdownWriter.WriteAsync` to produce one `work-item-{id}.md` file. Render expanded steps where each test case appears, alongside its comments, attachments and linked items. Keep the separate work item and test case writer overloads.
- Use `IMarkdownWriter.Render` for the same report text over MCP without a temporary file. The combined writer overload uses this renderer.
- Write UTF-8 Markdown with CRLF line endings, including multiline field and step content.
- Reject nonpositive root ids before provider access. Forward cancellation through work items, comment pages, test cases, shared steps and file writes. Propagate provider and shared step failures so a partial fetch is not presented as complete.
- Contract change: `RetrieveWorkItems.FetchRelated` includes parents. `Depth` accepts any positive value. Linked content is placed breadth first so shorter paths retain their available depth.
- Retrieval and Markdown rendering remain separate. The result is a connector read model, not a domain aggregate. Reporting has no provider dependency.

```csharp
var context = await connection.RelatedWorkItems.RetrieveAsync(workItemId, cancellationToken);
IMarkdownWriter writer = new MarkdownWriter();
var path = await writer.WriteAsync(context, directory, cancellationToken);
```

| Requirement | Verification in `AdoWorkItemTests` |
| --- | --- |
| Complete traversal, cycles, duplicate links, metadata, paged comments, deep linked test steps and matching rendered and file Markdown | `RetrieveAndWrite_AllLinksIncludeDeepTestCasesWithoutCyclesOrDuplicateItems` |
| Test Case root with shared steps | `RetrieveAndWrite_TestCaseRootExpandsSharedSteps` |
| Root with no links or test cases | `Retrieve_UnlinkedRootAvoidsTestCaseRequests` |
| More than 200 links | `Retrieve_MoreThanTwoHundredLinksUsesBoundedBatches` |
| Positive finite link depth, including more than two hops | `Retrieve_FiniteDepthStopsAtRequestedLinkBoundary` |
| Shorter paths retain depth for further links | `Retrieve_ShortestPathPreservesDepthForFurtherLinks` |
| Nonpositive depth is rejected before provider access | `Retrieve_NonpositiveDepthFailsBeforeProviderAccess` |
| Independent child and related link selection | `Retrieve_LinkFlagsControlChildrenAndOtherRelations` |
| Distinct requested roots | `Retrieve_DuplicateRootsRemainRootsDespiteTheirLinks` |
| Invalid root input | `Retrieve_InvalidRootFailsBeforeProviderAccess` |
| Cancellation before and during traversal | `Retrieve_PreCanceledCallAvoidsProviderAccess`, `Retrieve_CancellationStopsBeforeTheNextLinkBatch` |
| Provider access failures and invalid shared step references | `Retrieve_InaccessibleLinkedItemPropagatesFailure`, `Retrieve_InvalidSharedStepTypePropagatesFailure` |
| Existing writer overloads, multiline fields, table escaping, steps and CRLF | `Write_ExistingOverloadsRetainFieldsAndStepsWithCrLf` |
| Canceled file write has no directory side effect | `Write_PreCanceledCallCreatesNoDirectory` |

## Sources

- [Retrieval contracts and read models](Work/IRelatedWorkItemRetriever.cs)
- [General work item traversal](Work/WorkItemRetriever.cs)
- [Test case step expansion](TestCases/TestCaseRetriever.cs)
- [Markdown writer contract](Reporting/IMarkdownWriter.cs)
- [Work item report verification](../../tests/Epic.UnitTests/AdoWorkItemTests.cs)
