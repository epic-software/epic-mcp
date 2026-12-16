using Epic.Requests;

namespace Epic.Designer;

/// <summary>
/// What became of a recorded request.
/// </summary>
/// <typeparam name="T">The type of what the operation of the request returns.</typeparam>
public abstract record DesignerRequestWrite<T>
{
    private DesignerRequestWrite() { }

    /// <summary>
    /// The request is applied.
    /// </summary>
    /// <param name="Made">What the request made: the effects of this send, or those kept for a repeat.</param>
    /// <param name="Repeated">True when the request was applied before and this send is a repeat.</param>
    /// <param name="Value">
    /// What the operation returned. It is absent for a repeat, whose operation did not run.
    /// </param>
    public sealed record Committed(RequestMade Made, bool Repeated, T? Value) : DesignerRequestWrite<T>;

    /// <summary>
    /// The request ID was used before by a request with other content. Nothing changed.
    /// </summary>
    public sealed record Reused : DesignerRequestWrite<T>;
}
