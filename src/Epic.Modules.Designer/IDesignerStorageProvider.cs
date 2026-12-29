using Epic.Designer;
using Epic.Requests;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Modules.Designer;

/// <summary>
/// Supplies the storage of the Designer models that an installation keeps.
/// </summary>
/// <remarks>
/// <para>
/// The module opens no database itself. The process that composes it implements this interface for the database that
/// keeps the models, and hands it to <see cref="DesignerModule"/>.
/// </para>
/// <para>
/// An implementation always registers the stores of the definitions, the processes, the scenario creation and the
/// requirements: <see cref="IDesignerStore{TReader, TWriter}"/> for <see cref="IDesignerDefinitionReader"/>,
/// <see cref="IDesignerProcessReader"/>, <see cref="IDesignerScenarioCreationReader"/> and
/// <see cref="IDesignerRequirementReader"/>. It always registers <see cref="IDesignerRequestStore"/> too, on which
/// <c>designer_change</c> runs each typed request: the module is not composed without it. With
/// <see cref="DesignerStoragePorts.Providers"/> it also registers the stores of the sources, the evidence and the work
/// items, and <see cref="IDesignerReadStore{TReader}"/> for <see cref="IDesignerTraceReader"/>. With
/// <see cref="DesignerStoragePorts.Evidence"/> a shared host registers the same stores without any provider access, and
/// may register <see cref="IDesignerAuthor"/> to name the person who records an assessment. The rules of the
/// models are not its concern: the module applies them on what the storage answers.
/// </para>
/// </remarks>
public interface IDesignerStorageProvider
{
    /// <summary>
    /// Gets what the installation serves next to the models themselves.
    /// </summary>
    /// <value>The ports that <see cref="ConfigureServices"/> registers. It does not change after the storage is created.</value>
    DesignerStoragePorts Ports { get; }

    /// <summary>
    /// Gets the kind of installation that keeps the models, which decides the actions a tool demands and the request
    /// types that <c>designer_change</c> offers.
    /// </summary>
    /// <value>
    /// <see cref="InstallationKind.Standalone"/> for a PC on its own, <see cref="InstallationKind.Connected"/> for a PC
    /// that works on a host, and <see cref="InstallationKind.Shared"/> for a host that several people share. It does
    /// not change after the storage is created.
    /// </value>
    InstallationKind Kind { get; }

    /// <summary>
    /// Registers the stores of the Designer module, and what else the storage owns.
    /// </summary>
    /// <param name="services">The services of the host that composes the module.</param>
    void ConfigureServices(IServiceCollection services);

    /// <summary>
    /// Checks, before the module serves a request, that the storage is ready to be used.
    /// </summary>
    /// <param name="services">The services of the host.</param>
    /// <param name="cancellationToken">Ends the check.</param>
    /// <returns>Completion when the storage can serve requests. A failure stops the start of the host.</returns>
    ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken);
}
