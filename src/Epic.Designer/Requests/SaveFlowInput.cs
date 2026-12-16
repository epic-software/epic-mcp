namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that creates or edits a process flow and the steps it lists. The structure version that
/// an edit read is its precondition.
/// </summary>
/// <param name="Name">Name of the flow.</param>
/// <param name="ParentFlowId">ID of the parent flow (a UUID), or <see langword="null"/> for a root flow.</param>
/// <param name="Position">Position among the steps and child flows of the parent, or <see langword="null"/> for a root flow.</param>
/// <param name="ExpectedParentVersion">Structure version of the new parent, when the flow moves to it or changes position under it.</param>
/// <param name="ExpectedPreviousParentVersion">Structure version of the parent that the flow leaves, when it moves away.</param>
/// <param name="Steps">Steps to create, edit or retire, or <see langword="null"/> to change none.</param>
/// <param name="ChildPositions">New positions of direct child flows, or <see langword="null"/> to move none.</param>
public sealed record SaveFlowInput(string Name, string? ParentFlowId = null, int? Position = null, long? ExpectedParentVersion = null,
    long? ExpectedPreviousParentVersion = null, FlowStepInput[]? Steps = null, FlowChildPositionInput[]? ChildPositions = null);
