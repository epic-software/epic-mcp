namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// The kind of a call, which decides how a failure is reported.
/// </summary>
internal enum IndexApiCall
{
    /// <summary>A read. A failure never leaves a doubt about what is stored.</summary>
    Read,

    /// <summary>The creation of an index or a folder.</summary>
    Create,

    /// <summary>An upload, which has failures of its own for a missing destination and a conflict.</summary>
    Upload,

    /// <summary>A write under an ID its caller chose, which is safe to repeat and has the general failures.</summary>
    Save
}
