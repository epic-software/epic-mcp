namespace Epic.Designer.Requests;

/// <summary>
/// A new position of a direct child flow, which a request to save its parent sets.
/// </summary>
/// <param name="Id">ID of the child flow (a UUID).</param>
/// <param name="Position">New position among the steps and child flows of the parent, from 0.</param>
/// <param name="ExpectedVersion">Structure version of the child flow as last read.</param>
public sealed record FlowChildPositionInput(string Id, int Position, long ExpectedVersion);
