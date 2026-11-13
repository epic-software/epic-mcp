using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado;

/// <summary>
/// Preserves connection ownership while allowing SDK transport substitution inside the connector.
/// </summary>
internal interface IAdoConnection : IDisposable
{
    /// <summary>
    /// Defers authentication for SDK clients until an operation needs them.
    /// </summary>
    Task<T> GetClientAsync<T>(CancellationToken cancellationToken) where T : VssHttpClientBase;
}
