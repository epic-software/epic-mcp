namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// The answer in which a host states the version of the Designer API that it speaks.
/// </summary>
/// <param name="Version">The version of the contract.</param>
/// <param name="Evidence">Whether the host keeps implementation evidence and work-item links. A host that does not leaves it out.</param>
/// <param name="Catalog">Whether the host lists the workspaces it serves. A host that does not leaves it out.</param>
internal sealed record DesignerHostContract(int Version, bool Evidence = false, bool Catalog = false);
