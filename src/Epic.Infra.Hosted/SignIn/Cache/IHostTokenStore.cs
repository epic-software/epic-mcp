namespace Epic.Infra.Hosted.SignIn.Cache;

/// <summary>
/// Keeps the sign-in for one host between runs of local Epic, where only the person who signed in can read it.
/// </summary>
/// <remarks>
/// The sign-in command writes it and every running local Epic of that person reads it, so several processes use it at
/// the same time. A caller that replaces the tokens holds <see cref="LockAsync"/> while it reads, renews and writes.
/// </remarks>
public interface IHostTokenStore
{
    /// <summary>
    /// Gets whether this store can protect a sign-in on this PC. When it cannot, <see cref="Write"/> refuses.
    /// </summary>
    bool CanProtect { get; }

    /// <summary>
    /// Reads the sign-in for the host.
    /// </summary>
    /// <returns>The sign-in, or <see langword="null"/> when there is none that this person can read for this host.</returns>
    HostTokens? Read();

    /// <summary>
    /// Replaces the sign-in for the host.
    /// </summary>
    /// <param name="tokens">The sign-in to keep.</param>
    /// <exception cref="HostSignInException">The sign-in cannot be protected on this PC. Nothing was written.</exception>
    void Write(HostTokens tokens);

    /// <summary>
    /// Removes the sign-in for the host.
    /// </summary>
    void Clear();

    /// <summary>
    /// Waits until no other process or task replaces the sign-in, and keeps the others out until the result is disposed.
    /// </summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The hold on the store.</returns>
    Task<IDisposable> LockAsync(CancellationToken cancellationToken);
}
