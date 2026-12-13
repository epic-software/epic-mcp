using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Holds what the text of a plan names: the address, the choice and the digest.
/// </summary>
/// <param name="Index">The index the plan is for.</param>
/// <param name="DossierId">The one dossier the plan is for, or <see langword="null"/> for the whole index.</param>
/// <param name="PublishMine">Whether the local version of a dossier that changed in both places goes to the host.</param>
/// <param name="Digest">The digest of the comparison and the choice, as 64 uppercase hexadecimal characters.</param>
internal sealed record PublishPlanReference(IndexDestination Index, Guid? DossierId, bool PublishMine, string Digest);
