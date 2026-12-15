namespace Epic.Mcp.Launch;

/// <summary>
/// Opens the read-only view surface of a host to a view of the Epic app, for the launch of that view.
/// </summary>
/// <remarks>
/// <para>
/// Some clients display the app and refuse every tool call the app makes itself. The page of the app may still send
/// requests of its own to an address that its resource declares. A module whose data a host keeps gives the launch the
/// origin of that host and a short-lived, read-only ticket, and the app reads from the host with them.
/// </para>
/// <para>
/// The launch waits for the access for a limited time. A source that has no access to give, because the caller may not
/// read the data of the view, the installation is not signed in, the host cannot be reached, does not issue tickets or
/// gives no usable one, answers <see langword="null"/>, and the launch opens without it.
/// </para>
/// <para>
/// Any other exception of a source, one that it does not classify, does not reach the caller either: the launch catches
/// it, logs the view and the type of the exception, and opens without the access. Only a cancellation of the caller
/// ends the launch.
/// </para>
/// </remarks>
public interface IAppHostView
{
    /// <summary>
    /// Gets the identifier of the view that this source opens the host to, as the launch names the view.
    /// </summary>
    string View { get; }

    /// <summary>
    /// Gets the access of the signed-in person to the view surface of the host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The access, or <see langword="null"/> when there is none to give.</returns>
    /// <exception cref="OperationCanceledException">The cancellation is observed.</exception>
    ValueTask<AppHostAccess?> OpenAsync(CancellationToken cancellationToken);
}
