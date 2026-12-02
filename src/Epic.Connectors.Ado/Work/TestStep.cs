namespace Epic.Connectors.Ado.Work;

/// <summary>
/// One step of a test case.
/// </summary>
/// <param name="Action">The action as stored, which may be HTML.</param>
/// <param name="ExpectedResult">The expected result as stored, which may be HTML. Empty for a step that only acts.</param>
/// <param name="SharedStepsId">
/// The id of the shared steps work item the step comes from, or <see langword="null"/> for a step of the test
/// case itself.
/// </param>
internal sealed record TestStep(string Action, string ExpectedResult, int? SharedStepsId);
