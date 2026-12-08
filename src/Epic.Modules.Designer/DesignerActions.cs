namespace Epic.Modules.Designer;

/// <summary>
/// Names the capability actions that protect the Designer tool surface.
/// </summary>
internal static class DesignerActions
{
    /// <summary>
    /// Reads authored models and implementation evidence.
    /// </summary>
    internal const string Read = "designer.read";

    /// <summary>
    /// Edits Designer models and records evidence.
    /// </summary>
    internal const string Write = "designer.write";
}
