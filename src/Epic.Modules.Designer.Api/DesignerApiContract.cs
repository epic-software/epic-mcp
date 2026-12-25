using System.Text.Json.Serialization;

namespace Epic.Modules.Designer.Api;

/// <summary>
/// The answer in which a host states the version of the Designer API that it speaks.
/// </summary>
/// <remarks>
/// A PC reads it when a read answers 404, to tell a thing that does not exist from a host that has no Designer API, or
/// that has it without the route that was read.
/// </remarks>
/// <param name="Version">The version of the contract. It is raised when a route, a member or a request is removed or renamed.</param>
/// <param name="Evidence">
/// True when the host keeps implementation evidence and work-item links, and serves their routes. Left out otherwise.
/// </param>
/// <param name="Catalog">
/// True when the host lists the workspaces it serves at its catalogue route. Left out otherwise, as by every host that
/// was built before the route.
/// </param>
public sealed record DesignerApiContract(int Version,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Evidence = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Catalog = false)
{
    /// <summary>
    /// The version of the contract that this build serves.
    /// </summary>
    public const int CurrentVersion = 1;
}
