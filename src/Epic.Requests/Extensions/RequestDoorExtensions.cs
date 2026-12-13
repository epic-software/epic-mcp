namespace Epic.Requests;

/// <summary>
/// Extends <see cref="RequestDoor"/> with the name of each door.
/// </summary>
public static class RequestDoorExtensions
{
    /// <summary>
    /// Gets the name of a door as a record of a request carries it.
    /// </summary>
    /// <param name="door">The door.</param>
    /// <returns>The name in lower snake case, such as <c>model_tool</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="door"/> is not a known door.</exception>
    public static string Name(this RequestDoor door) => door switch
    {
        RequestDoor.ModelTool => "model_tool",
        RequestDoor.ViewTool => "view_tool",
        RequestDoor.Http => "http",
        _ => throw new ArgumentOutOfRangeException(nameof(door))
    };
}
