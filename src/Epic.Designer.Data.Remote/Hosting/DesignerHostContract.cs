namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// The answer in which a host states the version of the Designer API that it speaks.
/// </summary>
/// <param name="Version">The version of the contract.</param>
internal sealed record DesignerHostContract(int Version);
