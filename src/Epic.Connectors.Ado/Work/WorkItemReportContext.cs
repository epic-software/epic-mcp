namespace Epic.Connectors.Ado.Work;

/// <summary>
/// One work item with the work items it links to directly, which is everything a report shows.
/// </summary>
/// <param name="Root">The work item the report is about.</param>
/// <param name="Children">Its child work items, in the order of its links.</param>
/// <param name="Related">
/// Every other work item it links to, such as its parent and its test cases, in the order of its links. A work
/// item appears once: as a child when it is both.
/// </param>
internal sealed record WorkItemReportContext(
    WorkItemEvidence Root,
    IReadOnlyList<WorkItemEvidence> Children,
    IReadOnlyList<WorkItemEvidence> Related);
