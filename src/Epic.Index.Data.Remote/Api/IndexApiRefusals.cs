using Epic.Index.Domain;

namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// What local Epic says when a host refuses one operation, in words of its own.
/// </summary>
/// <remarks>
/// A failure answer of a host carries a message. A host writes that message from what went wrong on its side, and a
/// host that is built carelessly can repeat a header of the request in it, such as the token of the signed-in person.
/// So the operations beyond the first slice show nothing a host wrote: the status, the stated write outcome and the
/// stated member choose one of these sentences.
/// </remarks>
/// <param name="Invalid">Said when the host refuses the values of the request, with status 400.</param>
/// <param name="NotFound">Said when the host does not have what the request names, with status 404.</param>
/// <param name="Conflict">Said when what the host holds does not allow the request, with status 409.</param>
/// <param name="Unconfirmed">
/// Said when a write may have arrived and no usable answer about it came back. It names what makes repeating the write
/// safe. A read leaves nothing in doubt, so it is empty for a read.
/// </param>
internal sealed record IndexApiRefusals(string Invalid, string NotFound, string Conflict, string Unconfirmed = "")
{
    /// <summary>
    /// Gets what is said of a conflict about one member of the request, by the name of the member that a host states.
    /// </summary>
    /// <value>Empty for an operation whose refusal says all there is to say in <see cref="Conflict"/>.</value>
    internal IReadOnlyDictionary<string, string> ConflictsByMember { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Makes the failure for a conflict.
    /// </summary>
    /// <param name="member">The member that the host states, or <see langword="null"/>. It comes from the host.</param>
    /// <returns>
    /// The failure with the words for that member, or with <see cref="Conflict"/> when the host states none or one
    /// that local Epic does not know. A member that is not known is not passed on.
    /// </returns>
    internal IndexConflictException Conflicting(string? member) =>
        member is not null && ConflictsByMember.TryGetValue(member, out string? words) ? new(words, member) : new(Conflict);
}
