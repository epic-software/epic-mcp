namespace Epic.Providers.Http;

/// <summary>
/// Reports a transport or deadline failure without carrying provider-controlled exception text.
/// </summary>
public sealed class ProviderUnreachableException(bool requestDispatched) : Exception("The provider request did not complete.")
{
    /// <summary>
    /// Indicates whether the transport began sending the request.
    /// </summary>
    public bool RequestDispatched { get; } = requestDispatched;
}
