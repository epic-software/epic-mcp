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
    /// Gets the origin of the host for a page that sends requests to it itself.
    /// </summary>
    /// <value>
    /// The origin as a browser writes it, such as <c>https://epic.example</c>: <c>https://</c>, the host name in ASCII
    /// and lower case, with an internationalized name in punycode, and a port only when it is not the default one,
    /// without a trailing slash. The launch of the Index view hands it to the app, and the resource of the app declares
    /// it as the one address to connect to, so both are the same text. <see langword="null"/> when no page may read from
    /// the host, as for a host given as an IP address; the launch then asks for no ticket. The default is
    /// <see langword="null"/>. It does not change after the provider is created.
    /// </value>
    string? PageOrigin => null;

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
    /// with whatever those operations need to reach the host. A host that issues view tickets for the page of the app
    /// registers an <see cref="IIndexViewAccess"/> under the same key; without one the page reads through the tools only.
    /// </remarks>
    void ConfigureServices(IServiceCollection services);
}
