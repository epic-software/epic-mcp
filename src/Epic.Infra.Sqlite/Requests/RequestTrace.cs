using Epic.Requests;

namespace Epic.Infra.Sqlite;

/// <summary>
/// What the rest of the database knows about a request ID, outside the record of requests.
/// </summary>
/// <param name="Made">
/// The effects in receipt order, as the request itself or the tables of the module identify them, or
/// <see langword="null"/> when the module cannot identify the effects. A repeat must name the same things, so the kind and
/// address of every effect are compared.
/// </param>
/// <param name="IsTaken">
/// Whether the ID is in use outside the record of requests, such as by an upload through another door. A request that is
/// new to the record is then refused.
/// </param>
public sealed record RequestTrace(IReadOnlyList<RequestEffect>? Made, bool IsTaken = false);
