using System.Text.Json.Serialization;

namespace Epic.Index;

/// <summary>
/// States what an API over the Index operations offers: the version of its contract and its operations by name.
/// </summary>
/// <remarks>
/// A host answers it at one address. Local Epic reads it and refuses an operation that the host does not state. A host
/// that has no such answer is taken as a host of the six operations in <see cref="IndexContractOperations.FirstSlice"/>.
/// </remarks>
/// <param name="Version">The version of the contract. It is raised when a member or an operation is removed or renamed.</param>
/// <param name="Operations">The operations the host offers, by the names of <see cref="IndexContractOperations"/>.</param>
/// <param name="MaximumWriteBytes">
/// The largest request body of a write that the host accepts, in bytes, or <see langword="null"/> when the host does not
/// say. Local Epic leaves a document that does not fit before a publish writes anything. The host refuses a larger body
/// itself as well, so a host that does not say it is as safe, and only later to refuse.
/// </param>
public sealed record IndexContract(int Version, IReadOnlyList<string> Operations,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? MaximumWriteBytes = null);
