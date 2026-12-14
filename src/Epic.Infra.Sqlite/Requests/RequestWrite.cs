using System.Text.Json;
using Epic.Requests;

namespace Epic.Infra.Sqlite;

/// <summary>
/// How the write of a typed request ended.
/// </summary>
/// <typeparam name="TRefusal">The reasons of the module to refuse a request.</typeparam>
public closed record class RequestWrite<TRefusal>
{
    private RequestWrite() { }

    /// <summary>
    /// The effect and the row of the request are in the database.
    /// </summary>
    /// <param name="Made">What the request made.</param>
    /// <param name="Repeated">True when an earlier send committed the request and this one changed nothing.</param>
    public sealed record Committed(RequestMade Made, bool Repeated) : RequestWrite<TRefusal>;

    /// <summary>
    /// The module refused the request. Nothing was written.
    /// </summary>
    /// <param name="Reason">Why.</param>
    public sealed record Refused(TRefusal Reason) : RequestWrite<TRefusal>;

    /// <summary>
    /// The request ID was used before, for another request or through another door. Nothing was written.
    /// </summary>
    public sealed record Reused : RequestWrite<TRefusal>;

    /// <summary>
    /// The request is committed, and the receipt that is kept of it cannot be answered again. Nothing was written.
    /// </summary>
    /// <param name="Cause">What failed while the receipt was read, or <see langword="null"/> when it names something else.</param>
    public sealed record Damaged(JsonException? Cause) : RequestWrite<TRefusal>;
}
