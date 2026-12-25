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
    /// The Git source at the address is registered as the request states it. The effect names it also when it was
    /// registered with the same labels before.
    /// </summary>
    public const string Registered = "registered";

    /// <summary>
    /// The request linked the requirement at the address to the step that the effect names. The requirement itself
    /// stays as it was, at the wording version that the effect carries. For a work item, the address is that of the
    /// scenario or requirement, and the effect names the reference that unlinks the item.
    /// </summary>
    public const string Linked = "linked";

    /// <summary>
    /// The request unlinked the requirement at the address from the step that the effect names. The requirement
    /// stays, at the wording version that the effect carries.
    /// </summary>
    public const string Unlinked = "unlinked";

    /// <summary>
    /// The request removed the source text of code locations of the assessment at the address. The rest of the assessment
    /// stays as it was.
    /// </summary>
    public const string Redacted = "redacted";
}
