using Epic.Index;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Modules.Index;

/// <summary>
/// Supplies the indexes of the host that a connected installation shares with everyone who signs in there.
/// </summary>
/// <remarks>
/// The module does not know how the host is reached. The host process that composes the module hands it an
/// implementation, and the module then offers the indexes of that host next to the ones the installation keeps itself.
/// </remarks>
public interface IIndexHostProvider
{
    /// <summary>
    /// Gets the address of the host, as the tools name it to the person.
    /// </summary>
    /// <value>The address as text. It does not change after the provider is created.</value>
    string Address { get; }

    /// <summary>
    /// Registers the operations on the indexes of the host.
    /// </summary>
    /// <param name="services">The services of the process that composes the module.</param>
    /// <remarks>
    /// An implementation registers <see cref="IndexOperations"/> under the key <see cref="IndexStorage.Connected"/>,
    /// with whatever those operations need to reach the host.
    /// </remarks>
    void ConfigureServices(IServiceCollection services);
}
