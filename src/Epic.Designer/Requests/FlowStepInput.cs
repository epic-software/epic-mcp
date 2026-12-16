namespace Epic.Designer.Requests;

/// <summary>
/// One step that a request to save a flow creates, edits or retires.
/// </summary>
/// <param name="Id">Step ID (a UUID). An existing ID edits that step; a new one creates it.</param>
/// <param name="Label">Short label of the step.</param>
/// <param name="Description">What happens in the step.</param>
/// <param name="Position">Position among the steps and child flows of the flow, from 0.</param>
/// <param name="Retire">True retires the step.</param>
public sealed record FlowStepInput(string Id, string Label, string Description, int Position, bool Retire = false);
