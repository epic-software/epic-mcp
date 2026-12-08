namespace Epic.Workspace;

/// <summary>
/// Lets the host process own the checkout work that <see cref="CheckoutOperations"/> admitted.
/// </summary>
/// <remarks>
/// The host identifies itself, runs the work, and stops and awaits all of it when it shuts down. It
/// judges nothing: which work may run, and what its outcome means, is decided before and after the call.
/// </remarks>
public interface ICheckoutOperationScheduler
{
    /// <summary>
    /// Identifies this host process among the hosts that share the Epic database.
    /// </summary>
    /// <remarks>A process gets a new identity every time it starts, so the operations of a stopped process belong to no one.</remarks>
    Guid HostId { get; }

    /// <summary>
    /// Starts work that outlives the request that asked for it.
    /// </summary>
    /// <param name="work">The work. Its token is cancelled when the host stops. It must settle its own outcome and not throw.</param>
    /// <exception cref="ObjectDisposedException">The host is stopping.</exception>
    void Start(Func<CancellationToken, Task> work);

    /// <summary>
    /// Runs work within its request, and stops it too when the host stops.
    /// </summary>
    /// <typeparam name="T">What the work returns.</typeparam>
    /// <param name="work">The work. Its token is cancelled when the request is cancelled or the host stops.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>What the work returned.</returns>
    /// <exception cref="ObjectDisposedException">The host is stopping.</exception>
    Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}
