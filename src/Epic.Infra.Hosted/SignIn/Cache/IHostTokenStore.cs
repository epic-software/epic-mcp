using Epic.Infra.Hosted.Http;

namespace Epic.Infra.Hosted.SignIn.Cache;

/// <summary>
/// Keeps the sign-in for one host between runs of local Epic, where only the person who signed in can read it.
/// </summary>
/// <remarks>
/// <para>
/// The sign-in command writes it and every running local Epic of that person reads it, so several processes use it at
/// the same time. A caller that replaces or removes the tokens holds <see cref="LockAsync"/> while it does, and a
/// renewal holds it while it reads, renews and writes. A read takes no lock.
/// </para>
/// <para>
/// A write and a removal are not cancelled once they start: tokens that the authorization server issued are kept, or
/// the failure is reported.
/// </para>
/// </remarks>
public interface IHostTokenStore
{
    /// <summary>
    /// Gets whether this store can protect a sign-in on this PC. When it cannot, <see cref="WriteAsync"/> refuses.
    /// </summary>
    bool CanProtect { get; }

    /// <summary>
    /// Reads the sign-in for the host.
    /// </summary>
    /// <param name="cancellationToken">Stops waiting for a kept sign-in that another program has in use.</param>
    /// <returns>The sign-in, or <see langword="null"/> when there is none that this person can read for this host.</returns>
    /// <exception cref="HostUnavailableException">
    /// The kept sign-in stayed in use by another program, so whether there is one is not known now. The reason is
    /// <see cref="HostUnavailableReason.KeptSignInUnavailable"/>.
    /// </exception>
    Task<HostTokens?> ReadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the sign-in for the host.
    /// </summary>
    /// <param name="tokens">The sign-in to keep.</param>
    /// <returns>A task that completes when the sign-in is kept.</returns>
    /// <exception cref="HostSignInException">The sign-in cannot be protected on this PC. Nothing was written.</exception>
    /// <exception cref="HostUnavailableException">
    /// The sign-in could not be written now. The sign-in kept before stays. The draft of the new one is removed, and only
    /// when its removal fails as well does it stay, until the next sign-out removes it.
    /// The reason is <see cref="HostUnavailableReason.KeptSignInUnavailable"/>.
    /// </exception>
    Task WriteAsync(HostTokens tokens);

    /// <summary>
    /// Removes the sign-in for the host, with every draft of it that a failed write left.
    /// </summary>
    /// <returns>A task that completes when the sign-in is removed.</returns>
    /// <exception cref="HostUnavailableException">
    /// The sign-in or a draft of it could not be removed now. The kept sign-in stays and still works, so the removal can be
    /// tried again. The reason is <see cref="HostUnavailableReason.KeptSignInUnavailable"/>.
    /// </exception>
    Task ClearAsync();

    /// <summary>
    /// Waits until no other process or task replaces the sign-in, and keeps the others out until the result is disposed.
    /// </summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The hold on the store.</returns>
    /// <exception cref="HostUnavailableException">
    /// Another holder kept the store too long. The reason is <see cref="HostUnavailableReason.KeptSignInUnavailable"/>.
    /// </exception>
    Task<IDisposable> LockAsync(CancellationToken cancellationToken);
}
