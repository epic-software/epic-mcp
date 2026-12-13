using System.Text.Json;

namespace Epic.Requests;

/// <summary>
/// One typed request, as a caller sends it: the same six fields for every request type.
/// </summary>
/// <remarks>
/// The envelope is what the pipeline takes, whoever the caller is. A tool hands over its arguments, and another
/// door, such as a route of an API, would hand over the same record. The pipeline assumes nothing about the fields
/// beyond their types: it looks the type up, reads the target and checks the input itself.
/// </remarks>
/// <param name="Type">Name of the request type, such as <c>index.add_document</c>.</param>
/// <param name="Version">Version of the contract that the caller read.</param>
/// <param name="RequestId">
/// ID of this request. The same ID with the same content is a repeat and returns the first result. The same ID
/// with other content is refused.
/// </param>
/// <param name="Target">Address of what the request acts on.</param>
/// <param name="Preconditions">What must hold, as the contract names it, or <see langword="null"/> for none.</param>
/// <param name="Input">The fields of the request type, as its contract gives them.</param>
public sealed record RequestEnvelope(string Type, int Version, Guid RequestId, string Target, JsonElement? Preconditions, JsonElement Input)
{
    /// <summary>
    /// The names of the six members as a request carries them.
    /// </summary>
    /// <remarks>
    /// A door, a contract and a receipt take the names from here, so a member is renamed in one place. A door
    /// that declares the members as its own arguments checks them against <see cref="All"/> when it starts. The
    /// fingerprint does not use them: its layout has names of its own, which stay as they are for as long as a
    /// stored fingerprint of that layout exists.
    /// </remarks>
    public static class Names
    {
        /// <summary>
        /// Names the member that holds the name of the request type.
        /// </summary>
        public const string Type = "type";

        /// <summary>
        /// Names the member that holds the version of the contract.
        /// </summary>
        public const string Version = "version";

        /// <summary>
        /// Names the member that holds the ID of the request.
        /// </summary>
        public const string RequestId = "requestId";

        /// <summary>
        /// Names the member that holds the address the request acts on.
        /// </summary>
        public const string Target = "target";

        /// <summary>
        /// Names the member that holds what must hold.
        /// </summary>
        public const string Preconditions = "preconditions";

        /// <summary>
        /// Names the member that holds the fields of the request type.
        /// </summary>
        public const string Input = "input";

        /// <summary>
        /// Gets the six names, in the order a contract shows them.
        /// </summary>
        public static IReadOnlyList<string> All { get; } = [Type, Version, RequestId, Target, Preconditions, Input];
    }
}
