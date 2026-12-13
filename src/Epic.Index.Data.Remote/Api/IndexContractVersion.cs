namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// The one member of the answer about the contract that every version of it has: the version itself.
/// </summary>
/// <remarks>
/// It is read before the rest of the answer. A higher version may have other members and give the known ones another
/// form, so whether <see cref="IndexContract"/> fits is asked only of a version that this build knows.
/// </remarks>
/// <param name="Version">The version of the contract that the host speaks.</param>
internal sealed record IndexContractVersion(int Version);
