namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// What local Epic says when a host refuses one operation, in words of its own.
/// </summary>
/// <remarks>
/// A failure answer of a host carries a message. A host writes that message from what went wrong on its side, and a
/// host that is built carelessly can repeat a header of the request in it, such as the token of the signed-in person.
/// So the operations beyond the first slice show nothing a host wrote: the status and the stated write outcome choose
/// one of these sentences.
/// </remarks>
/// <param name="Invalid">Said when the host refuses the values of the request, with status 400.</param>
/// <param name="NotFound">Said when the host does not have what the request names, with status 404.</param>
/// <param name="Conflict">Said when what the host holds does not allow the request, with status 409.</param>
/// <param name="Unconfirmed">
/// Said when a write may have arrived and no usable answer about it came back. It names what makes repeating the write
/// safe. A read leaves nothing in doubt, so it is empty for a read.
/// </param>
internal sealed record IndexApiRefusals(string Invalid, string NotFound, string Conflict, string Unconfirmed = "");
