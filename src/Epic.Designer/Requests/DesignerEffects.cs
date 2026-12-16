namespace Epic.Designer.Requests;

/// <summary>
/// Names what a request of Designer did to a thing, in the words that its receipt carries.
/// </summary>
public static class DesignerEffects
{
    /// <summary>
    /// The request created the thing.
    /// </summary>
    public const string Created = "created";

    /// <summary>
    /// The request changed the thing, which has a new version now.
    /// </summary>
    public const string Revised = "revised";

    /// <summary>
    /// The request removed the thing.
    /// </summary>
    public const string Removed = "removed";

    /// <summary>
    /// The request linked the requirement at the address to the step that the effect names. The requirement itself
    /// stays as it was, at the wording version that the effect carries.
    /// </summary>
    public const string Linked = "linked";

    /// <summary>
    /// The request unlinked the requirement at the address from the step that the effect names. The requirement
    /// stays, at the wording version that the effect carries.
    /// </summary>
    public const string Unlinked = "unlinked";
}
