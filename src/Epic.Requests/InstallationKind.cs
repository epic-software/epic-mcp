namespace Epic.Requests;

/// <summary>
/// Names the kind of installation that a module is composed in.
/// </summary>
/// <remarks>
/// A request type states for each kind whether it is offered there and which actions it demands. The host that
/// composes a module states the kind. A further kind is a new member here and a new row in the table of each
/// request type. No step of the pipeline changes for it.
/// </remarks>
public enum InstallationKind
{
    /// <summary>
    /// The database on the PC is the only storage, and the person is its only reader.
    /// </summary>
    Standalone,

    /// <summary>
    /// The PC also reaches a host. A request still writes to the database on the PC.
    /// </summary>
    Connected
}
