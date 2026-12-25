namespace Epic.Modules.Designer;

/// <summary>
/// Names what an installation serves next to the Designer models themselves: the definitions, the processes, the
/// scenario creation and the requirements.
/// </summary>
/// <remarks>
/// The module offers a tool only when the installation serves what the tool needs, and resolves nothing else. A
/// storage therefore registers no store for a port it does not serve.
/// </remarks>
[Flags]
public enum DesignerStoragePorts
{
    /// <summary>
    /// The installation serves the models and nothing else, as a server that several people share does.
    /// </summary>
    None = 0,

    /// <summary>
    /// The installation has the provider connections, tokens and Git checkouts of a PC, which the Workspace module
    /// gives access to. The module then offers the sources, the evidence, the traces and the work item links.
    /// </summary>
    Providers = 1,

    /// <summary>
    /// A host that several people share keeps the evidence and work-item links that PCs record. It registers the stores
    /// of the sources, the evidence, the work items and the traces, and no provider access. The module then offers the
    /// request types that fill them and registers the services that read them. It has no meaning on a PC, which has
    /// <see cref="Providers"/>.
    /// </summary>
    Evidence = 2
}
