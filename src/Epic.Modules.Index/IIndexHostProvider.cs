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
    /// Starts one operation whose requests must all use the same sign-in, even across a wait for confirmation.
    /// </summary>
    /// <returns>A scope that ends with the tool call or resource read.</returns>
    IDisposable BeginOperation();

    /// <summary>
    /// Gets the non-secret identifier of the sign-in used by the current operation.
    /// </summary>
    /// <remarks>
    /// Keep the identifier stable across token renewals and change it on each new sign-in. A publish plan cannot
    /// be confirmed across calls when the provider cannot identify the sign-in.
    /// </remarks>
    /// <value>The identifier, or <see langword="null"/> when no sign-in can be identified.</value>
    string? SignedInAs { get; }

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
