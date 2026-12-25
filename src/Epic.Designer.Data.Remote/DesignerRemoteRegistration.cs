using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Designer.Data.Remote.Services;
using Epic.Infra.Hosted.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Designer.Data.Remote;

/// <summary>
/// Binds the Designer reads and the recorded evidence of a connected PC to the Designer API of the host, over the same signed-in connection as
/// Index and Backlog. No local store participates.
/// </summary>
public static class DesignerRemoteRegistration
{
    /// <summary>
    /// Registers <see cref="IDesignerDefinitions"/>, <see cref="IDesignerProcesses"/> and <see cref="IDesignerRequirements"/>
    /// as reads of the host, under the key <see cref="DesignerStorage.Connected"/>. Their changes are refused and send
    /// nothing. Under the same key it registers <see cref="IDesignerWorkspaces"/>, which lists the workspaces the host
    /// serves, and the records of the host: the Git sources, the evidence, the work-item
    /// links and the traces, whose writes are typed requests. They need the <see cref="HostConnection"/> that
    /// <c>AddHostConnection</c> registers.
    /// </summary>
    /// <remarks>
    /// The key keeps the services of the host beside the local services of the same interfaces, which a PC registers
    /// without a key. So nothing that asks for a service without a key reaches the host by accident.
    /// </remarks>
    /// <param name="services">The services of the process.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddRemoteDesignerServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton(provider => new DesignerHost(provider.GetRequiredService<HostConnection>()));
        services.AddKeyedSingleton<IDesignerDefinitions, RemoteDesignerDefinitions>(DesignerStorage.Connected);
        services.AddKeyedSingleton<IDesignerProcesses, RemoteDesignerProcesses>(DesignerStorage.Connected);
        services.AddKeyedSingleton<IDesignerRequirements, RemoteDesignerRequirements>(DesignerStorage.Connected);
        services.AddKeyedSingleton<IDesignerWorkspaces, RemoteDesignerWorkspaces>(DesignerStorage.Connected);
        services.AddSingleton<DesignerHostRequests>();
        services.AddSingleton<IDesignerHostOperation, DesignerHostOperation>();
        services.AddKeyedSingleton<IDesignerSourceRecords, RemoteDesignerSourceRecords>(DesignerStorage.Connected);
        services.AddKeyedSingleton<IDesignerEvidenceRecords, RemoteDesignerEvidenceRecords>(DesignerStorage.Connected);
        services.AddKeyedSingleton<IDesignerWorkItemRecords, RemoteDesignerWorkItemRecords>(DesignerStorage.Connected);
        services.AddKeyedSingleton<IDesignerTraces, RemoteDesignerTraces>(DesignerStorage.Connected);
        return services;
    }
}
