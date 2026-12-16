using System.ComponentModel;

namespace Epic.Modules.Designer.Reading;

/// <summary>
/// Describes one domain in the catalogue of a workspace, with the addresses that read it and its lists.
/// </summary>
/// <param name="Id">ID of the domain.</param>
/// <param name="Name">Name of the domain.</param>
/// <param name="Version">Version of the domain.</param>
/// <param name="Address">Address of the domain.</param>
/// <param name="ScenarioList">Address of the scenarios of the domain.</param>
/// <param name="FlowList">Address of the process flows of the domain.</param>
internal sealed record DesignerCatalogDomain(
    [property: Description("ID of the domain.")] string Id,
    [property: Description("Name of the domain.")] string Name,
    [property: Description("Current version of the domain, for edits.")] long Version,
    [property: Description("Address of the domain. Pass it to designer_read to read its concepts, fields and relationships.")] string Address,
    [property: Description("Address of the scenarios of the domain. Pass it to designer_read to read them, in pages.")] string ScenarioList,
    [property: Description("Address of the process flows of the domain. Pass it to designer_read to read them, in pages.")] string FlowList);
