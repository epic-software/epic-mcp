using Epic.Connectors.Ado.TestCases;

namespace Epic.Connectors.Ado.Work;

/// <summary>
/// Keeps expanded test steps beside the work item tree so reporting needs no Azure DevOps access.
/// </summary>
/// <param name="Root">Root with all reachable work items, each included once.</param>
/// <param name="TestCases">Test cases found anywhere in the tree, including the root, with shared steps expanded.</param>
public sealed record RelatedWorkItems(WorkItemInfo Root, IReadOnlyList<TestCaseInfo> TestCases);
