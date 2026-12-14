using Epic.Requests;

namespace Epic.Infra.Sqlite;

/// <summary>
/// What the rest of the database knows about a request ID, outside the record of requests.
/// </summary>
/// <param name="Made">
/// What a request with this ID made, as the request itself or the tables of the module tell it, or
/// <see langword="null"/> when neither does. A kept receipt that names another thing would give the caller a wrong address to go on with, so it
/// counts as damaged. Only the kind and the address are compared.
/// </param>
/// <param name="IsTaken">
/// Whether the ID is in use outside the record of requests, such as by an upload through another door. A request that is
/// new to the record is then refused.
/// </param>
public sealed record RequestTrace(RequestEffect? Made, bool IsTaken = false);
