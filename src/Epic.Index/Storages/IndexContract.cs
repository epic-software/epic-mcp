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
public sealed record IndexContract(int Version, IReadOnlyList<string> Operations);
