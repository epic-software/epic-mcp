namespace Epic.Modules.Designer.Api;

/// <summary>
/// The answer in which a host states the version of the Designer API that it speaks.
/// </summary>
/// <remarks>
/// A PC reads it when a read answers 404, to tell a thing that does not exist from a host that has no Designer API.
/// </remarks>
/// <param name="Version">The version of the contract. It is raised when a route, a member or a request is removed or renamed.</param>
public sealed record DesignerApiContract(int Version)
{
    /// <summary>
    /// The version of the contract that this build serves.
    /// </summary>
    public const int CurrentVersion = 1;
}
