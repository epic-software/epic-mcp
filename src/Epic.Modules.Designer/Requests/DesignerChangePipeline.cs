using Epic.Designer.Requests;
using Epic.Requests;

namespace Epic.Modules.Designer.Requests;

/// <summary>
/// Holds what the tool of typed requests needs in one installation: the request types of its kind and the pipeline
/// that runs them.
/// </summary>
/// <remarks>
/// The module registers one instance. The operations a request runs on are resolved per call, because the services
/// behind them belong to the storage of the installation. Immutable after construction and safe for concurrent use.
/// </remarks>
internal sealed class DesignerChangePipeline
{
    /// <summary>
    /// Composes the pipeline over the request types of the installation.
    /// </summary>
    /// <param name="registry">The request types that the installation offers.</param>
    /// <param name="recorder">Takes the record of each request.</param>
    internal DesignerChangePipeline(RequestRegistry<DesignerRequestOperations> registry, IRequestRecorder recorder)
    {
        ArgumentNullException.ThrowIfNull(registry);
        Registry = registry;
        Pipeline = new(registry, DesignerToolPolicy.Invocation, recorder);
    }

    /// <summary>
    /// Gets the request types that the installation offers.
    /// </summary>
    internal RequestRegistry<DesignerRequestOperations> Registry { get; }

    /// <summary>
    /// Gets the pipeline that runs a request.
    /// </summary>
    internal RequestPipeline<DesignerRequestOperations> Pipeline { get; }
}
