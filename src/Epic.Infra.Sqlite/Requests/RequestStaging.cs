using Epic.Requests;

namespace Epic.Infra.Sqlite;

/// <summary>
/// What the module answers once it staged the effect of a new request, or found a reason to refuse it.
/// </summary>
/// <typeparam name="TRefusal">The reasons of the module.</typeparam>
public closed record class RequestStaging<TRefusal>
{
    private RequestStaging() { }

    /// <summary>
    /// The effect is staged in the context of the write. Nothing is saved yet.
    /// </summary>
    /// <param name="Made">What the request makes, as the record of requests keeps it.</param>
    public sealed record Staged(RequestMade Made) : RequestStaging<TRefusal>;

    /// <summary>
    /// The state that is retained does not allow the request. Whatever was staged is dropped.
    /// </summary>
    /// <param name="Reason">Why.</param>
    public sealed record Refused(TRefusal Reason) : RequestStaging<TRefusal>;
}
