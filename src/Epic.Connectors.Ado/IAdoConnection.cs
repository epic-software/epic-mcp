using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado;

/// <summary>
/// Lets connector composition select SDK transport while each operation owns its connection.
/// </summary>
public interface IAdoConnection : IDisposable
{
    /// <summary>
    /// Defers authentication for SDK clients until an operation needs them.
    /// </summary>
    Task<T> GetClientAsync<T>(CancellationToken cancellationToken) where T : VssHttpClientBase;
}
