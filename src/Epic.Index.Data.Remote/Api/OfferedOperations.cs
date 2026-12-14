using System.Collections.Frozen;

namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// What a host said it offers, as local Epic keeps it between two questions.
/// </summary>
/// <param name="Names">The operations the host offers that this build knows, by their names in <see cref="IndexContractOperations"/>.</param>
/// <param name="IsNewer">True when the host speaks a newer version of the contract than this build reads.</param>
/// <param name="MaximumWriteBytes">The largest body of a write that the host accepts, or <see langword="null"/> when it does not say.</param>
/// <param name="ReadAt">The timestamp of the clock when the host was asked.</param>
internal sealed record OfferedOperations(FrozenSet<string> Names, bool IsNewer, long? MaximumWriteBytes, long ReadAt);
