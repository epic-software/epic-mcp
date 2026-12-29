using Epic.Designer.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Modules.Designer;

/// <summary>
/// The services over one storage that the tools for Git sources, evidence, traces and work items call. Each is resolved
/// when a tool needs it, so a trace needs nothing of the provider tools.
/// </summary>
/// <param name="services">The services of the installation.</param>
/// <param name="key">The key of the storage, or <see langword="null"/> for the database of this PC.</param>
internal sealed class DesignerEvidenceServices(IServiceProvider services, DesignerStorage? key)
{
    /// <summary>
    /// Gets the Git sources.
    /// </summary>
    internal IDesignerSources Sources => Get<IDesignerSources>();

    /// <summary>
    /// Gets the assessments. Over a host it is an <see cref="IDesignerConnectedEvidence"/>.
    /// </summary>
    internal IDesignerEvidence Evidence => Get<IDesignerEvidence>();

    /// <summary>
    /// Gets the work-item links.
    /// </summary>
    internal IDesignerWorkItems WorkItems => Get<IDesignerWorkItems>();

    /// <summary>
    /// Gets the traces.
    /// </summary>
    internal IDesignerTraces Traces => Get<IDesignerTraces>();

    private T Get<T>() where T : notnull => key is { } storage ? services.GetRequiredKeyedService<T>(storage) : services.GetRequiredService<T>();
}
