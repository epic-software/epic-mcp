namespace Epic.Requests;

/// <summary>
/// What is logged of one request that reached the step that looks up its type, also of a refused one.
/// </summary>
/// <remarks>
/// <para>
/// Each member is a registered name, a number, an ID or a digest in a fixed form, so a record holds no text that a
/// client wrote. A request whose type is not registered is recorded under <see cref="UnknownType"/>, because the
/// name it gave is the client's text.
/// </para>
/// <para>
/// This is the log line. The durable answer to who did what is the row that a store keeps of a request that
/// committed, which <see cref="RequestEntry"/> describes.
/// </para>
/// </remarks>
/// <param name="Type">Name of the request type as it is registered, or <see cref="UnknownType"/>.</param>
/// <param name="Version">Version that the request named.</param>
/// <param name="RequestId">ID of the request.</param>
/// <param name="Outcome">What the request settled about its write.</param>
/// <param name="Code">The reason of a refusal, or <see langword="null"/> for a success.</param>
/// <param name="Door">The door the request came through.</param>
/// <param name="Confirmed">True when a person said yes to this request before it ran.</param>
/// <param name="Fingerprint">
/// The fingerprint of the request, or <see langword="null"/> for a request that was refused before its content was
/// read: one that named nothing offered, and one of a caller without the permission. A request whose content holds
/// text that is not valid Unicode has no fingerprint either, because such text has no canonical form.
/// </param>
public sealed record RequestRecord(string Type, int Version, Guid RequestId, RequestOutcome Outcome, RequestCode? Code, RequestDoor Door,
    bool Confirmed, string? Fingerprint)
{
    /// <summary>
    /// What a record names as the type of a request whose type is not registered.
    /// </summary>
    public const string UnknownType = "unknown";
}

/// <summary>
/// Takes the record of each request, as the last step of the pipeline.
/// </summary>
/// <remarks>
/// The library references no logging package. A host supplies the implementation that writes the log line.
/// </remarks>
public interface IRequestRecorder
{
    /// <summary>
    /// Records one request. Called once for each request that reached the lookup of its type, after its receipt is built.
    /// </summary>
    /// <param name="record">What to record.</param>
    void Record(RequestRecord record);
}
