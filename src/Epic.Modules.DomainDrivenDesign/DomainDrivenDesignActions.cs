using Epic.DomainDrivenDesign.Domain;
using Epic.Mcp;

namespace Epic.Modules.DomainDrivenDesign;

/// <summary>
/// Names the capability actions the DomainDrivenDesign module declares and demands.
/// </summary>
internal static class DomainDrivenDesignActions
{
    /// <summary>
    /// Reads the domain model.
    /// </summary>
    internal const string Read = "domain-driven-design.read";

    /// <summary>
    /// Creates, replaces and removes definitions.
    /// </summary>
    internal const string Write = "domain-driven-design.write";
}

/// <summary>
/// Applies the DomainDrivenDesign module's one failure policy to every tool.
/// </summary>
internal static class DomainDrivenDesignToolEnvelope
{
    /// <summary>
    /// Shared envelope: definition rule violations and argument faults reach the caller; everything else propagates.
    /// </summary>
    internal static ToolEnvelope Instance { get; } = new("DomainDrivenDesign access is not authorized.", error =>
        error is DefinitionEditException or ArgumentException);
}
