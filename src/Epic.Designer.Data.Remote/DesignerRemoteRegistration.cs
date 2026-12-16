using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Designer.Data.Remote.Services;
using Epic.Infra.Hosted.Http;
using Epic.Requests;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Designer.Data.Remote;

/// <summary>
/// Binds the Designer services of a connected PC to the Designer API of the host, over the same signed-in connection
/// as Index and Backlog. No local store participates.
/// </summary>
public static class DesignerRemoteRegistration
{
    /// <summary>
    /// Registers <see cref="IDesignerDefinitions"/>, <see cref="IDesignerProcesses"/>, <see cref="IDesignerScenarioCreation"/>
    /// and <see cref="IDesignerRequirements"/> as calls to the host, under the key <see cref="DesignerStorage.Connected"/>.
    /// They need the <see cref="HostConnection"/> that <c>AddHostConnection</c> registers.
    /// </summary>
    /// <remarks>
    /// The key keeps the services of the host beside the local services of the same interfaces, which a PC registers
    /// without a key. So nothing that asks for a service without a key reaches the host by accident.
    /// </remarks>
    /// <param name="services">The services of the process.</param>
    /// <param name="door">The door that the requests of this PC come through. The host records it with each write.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddRemoteDesignerServices(this IServiceCollection services, RequestDoor door)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton(provider => new DesignerHost(provider.GetRequiredService<HostConnection>(), door));
        services.AddKeyedSingleton<IDesignerDefinitions, RemoteDesignerDefinitions>(DesignerStorage.Connected);
        services.AddKeyedSingleton<IDesignerProcesses, RemoteDesignerProcesses>(DesignerStorage.Connected);
        services.AddKeyedSingleton<IDesignerScenarioCreation, RemoteDesignerScenarioCreation>(DesignerStorage.Connected);
        services.AddKeyedSingleton<IDesignerRequirements, RemoteDesignerRequirements>(DesignerStorage.Connected);
        return services;
    }
}
