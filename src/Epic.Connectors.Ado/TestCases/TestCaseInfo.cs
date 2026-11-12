namespace Epic.Connectors.Ado.TestCases;

/// <summary>
/// Describes one test case with its steps in execution order.
/// </summary>
/// <param name="Id">Work item id of the test case.</param>
/// <param name="Title">Title.</param>
/// <param name="State">Workflow state.</param>
/// <param name="AssignedTo">Display name of the assignee, null when unassigned.</param>
/// <param name="Fields">Every field except the steps XML, by reference name, values as text.</param>
/// <param name="Steps">Steps in execution order, shared steps expanded in place.</param>
public sealed record TestCaseInfo(int Id, string Title, string State, string? AssignedTo,
    IReadOnlyDictionary<string, string> Fields, IReadOnlyList<TestStep> Steps);

/// <summary>
/// Describes one step of a test case.
/// </summary>
/// <param name="Action">Action as stored, which may be HTML.</param>
/// <param name="ExpectedResult">Expected result as stored, which may be HTML; empty for an action-only step.</param>
/// <param name="SharedStepsId">Work item id of the shared steps the step came from, null for an own step.</param>
public sealed record TestStep(string Action, string ExpectedResult, int? SharedStepsId);
