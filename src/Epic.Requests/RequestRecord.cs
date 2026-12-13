namespace Epic.Requests;

/// <summary>
/// What is recorded of one request that reached the step that looks up its type.
/// </summary>
/// <remarks>
/// Each member is a registered name, a number or an ID in a fixed form, so a record holds no text that a client
/// wrote. A request whose type is not registered is recorded under <see cref="UnknownType"/>, because the name it
/// gave is the client's text.
/// </remarks>
/// <param name="Type">Name of the request type as it is registered, or <see cref="UnknownType"/>.</param>
/// <param name="Version">Version that the request named.</param>
/// <param name="RequestId">ID of the request.</param>
/// <param name="Outcome">What the request settled about its write.</param>
/// <param name="Code">The reason of a refusal, or <see langword="null"/> for a success.</param>
public sealed record RequestRecord(string Type, int Version, Guid RequestId, RequestOutcome Outcome, RequestCode? Code)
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
