namespace Epic.Requests;

/// <summary>
/// Names the door a request came through.
/// </summary>
public enum RequestDoor
{
    /// <summary>
    /// A tool that a model calls.
    /// </summary>
    ModelTool,

    /// <summary>
    /// A tool that only a view calls.
    /// </summary>
    ViewTool,

    /// <summary>
    /// A route of an HTTP contract.
    /// </summary>
    Http
}

/// <summary>
/// Holds the name of each door.
/// </summary>
public static class RequestDoors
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

/// <summary>
/// Where a request came from: the door, and who asked.
/// </summary>
/// <remarks>
/// The door itself states both: the tool or the route that calls the pipeline passes them. A request cannot name
/// its own caller, so nothing here is read from an envelope.
/// </remarks>
/// <param name="Door">The door the request came through.</param>
/// <param name="Asker">
/// The identity of the person who asked, as the host knows the person, or <see langword="null"/> on a PC, which has
/// one person.
/// </param>
public sealed record RequestOrigin(RequestDoor Door, string? Asker = null);
