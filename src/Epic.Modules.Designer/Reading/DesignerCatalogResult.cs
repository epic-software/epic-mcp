using System.ComponentModel;

namespace Epic.Modules.Designer.Reading;

/// <summary>
/// Declares what <c>designer_catalog</c> returns, and what <c>designer_read</c> returns for the address of a workspace.
/// </summary>
/// <param name="Address">The address of the workspace.</param>
/// <param name="Domains">The domains of the workspace.</param>
/// <param name="DomainList">The address of the domains, read in pages.</param>
/// <param name="RequirementList">The address of the shared requirements, read in pages.</param>
internal sealed record DesignerCatalogResult(
    [property: Description("Address of the workspace. Pass it to designer_read to read this answer again.")] string Address,
    [property: Description("The context definitions (domains) of the workspace, each with its addresses.")] IReadOnlyList<DesignerCatalogDomain> Domains,
    [property: Description("Address of the list of domains. Pass it to designer_read to read the domains with all their details, in pages.")] string DomainList,
    [property: Description("Address of the list of shared requirements. Pass it to designer_read to read them, in pages.")] string RequirementList);
