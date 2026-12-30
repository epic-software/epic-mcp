namespace Epic.Workspace.Contracts;

/// <summary>
/// Separates host access from the approval required to use a credential for a workspace.
/// </summary>
/// <remarks>
/// <para>
/// The transports of the host share one implementation and ask it anew for every operation. An implementation
/// is safe to call from any thread and never throws for a missing or refused token: the credential it returns
/// says so.
/// </para>
/// <para>
/// A hosted read asks <see cref="ForConnectionAsync"/> and a review call asks <see cref="ForOriginAsync"/>.
/// Both have an implementation here that answers from the synchronous members, as a host with one configured
/// token per provider needs. A host that issues a credential per connection implements both, and may wait
/// for its provider while it does. Such a host reports that it can issue none by throwing a
/// <see cref="WorkspaceProviderException"/>, whose message a caller may see and which names no secret.
/// </para>
/// <para>
/// The synchronous members know neither the access nor the repositories of a request and may not wait, so
/// they cannot carry the decision of a host that issues a credential per request. On such a host
/// <see cref="ForHost"/> and <see cref="IsConfigured"/> answer for a token of the host alone, and
/// <see cref="ForConnection"/> issues nothing: it returns a credential under <see cref="ProviderGrant.Host"/>
/// without a token, with which nothing is sent. A caller on such a host asks the asynchronous members.
/// </para>
/// </remarks>
public interface IProviderCredentials
{
    /// <summary>
    /// Gets the current credential for host-level provider operations.
    /// </summary>
    /// <param name="provider">The provider as a credential names it: "GitHub" or "AzureDevOps".</param>
    /// <returns>
    /// A credential under <see cref="ProviderGrant.Host"/>. It carries no token when none is configured, when
    /// the configured token is refused or when the provider is unknown.
    /// </returns>
    ProviderCredential ForHost(string provider);

    /// <summary>
    /// Gets a credential only when the workspace and endpoint have been approved.
    /// </summary>
    /// <remarks>
    /// This is the answer of a source that needs no wait and issues one credential per connection. No hosted
    /// read calls it directly: a read asks <see cref="ForConnectionAsync"/>, which answers from here unless
    /// the source implements it. A source that issues a credential per request implements
    /// <see cref="ForConnectionAsync"/> and has no answer here. It returns a credential under
    /// <see cref="ProviderGrant.Host"/> without a token and does not throw. A hosted read that is handed that
    /// credential sends nothing and fails as unavailable. Such a source does not return the anonymous
    /// credential, because a read would then go out as a public read without the decision of the source.
    /// </remarks>
    /// <param name="connection">The provider connection of a workspace that a read goes through.</param>
    /// <returns>
    /// A credential under <see cref="ProviderGrant.Workspace"/>. It carries the token of the host only when the
    /// operator approved the workspace for the endpoint of the connection, and permits an anonymous read
    /// otherwise. From a source that issues a credential per request: a credential under
    /// <see cref="ProviderGrant.Host"/> without a token.
    /// </returns>
    ProviderCredential ForConnection(WorkspaceProviderConnection connection);

    /// <summary>
    /// Reports whether a usable host credential is available without exposing it.
    /// </summary>
    /// <param name="provider">The provider as a credential names it: "GitHub" or "AzureDevOps".</param>
    /// <returns>
    /// <see langword="true"/> when a token is configured for the provider and was not refused; otherwise
    /// <see langword="false"/>.
    /// </returns>
    bool IsConfigured(string provider);

    /// <summary>
    /// Gets the credential of one hosted read, for the connection it goes through, what it does and the
    /// repositories it is for.
    /// </summary>
    /// <remarks>
    /// The implementation here answers <see cref="ForConnection"/> for the connection of the request and
    /// ignores the access and the repositories.
    /// </remarks>
    /// <param name="request">The connection, the access and the repositories of the read.</param>
    /// <param name="cancellationToken">Cancels the request on behalf of the caller of the read.</param>
    /// <returns>
    /// A credential under <see cref="ProviderGrant.Workspace"/> for the provider of the connection: with a
    /// token when the connection may use one, anonymous when the read may only see public content.
    /// </returns>
    /// <exception cref="WorkspaceProviderException">
    /// No credential can be issued for the connection now. The read fails with this exception. A source that
    /// knows why states the reason, and the wait when there is one, with the factory of that reason, such as
    /// <see cref="WorkspaceProviderException.CredentialRefused"/> or <see cref="WorkspaceProviderException.RateLimited"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    ValueTask<ProviderCredential> ForConnectionAsync(ProviderCredentialRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ValueTask.FromResult(ForConnection(request.Connection));
    }

    /// <summary>
    /// Gets the credential of one review call, for the repository or account it addresses and what it does
    /// there.
    /// </summary>
    /// <remarks>
    /// The implementation here answers <see cref="ForHost"/> for the provider of the request, whatever the
    /// origin and the access.
    /// </remarks>
    /// <param name="request">The provider, the origin and the access of the call.</param>
    /// <param name="cancellationToken">
    /// Cancels the request when the caller cancels or the budget of the review operation is spent.
    /// </param>
    /// <returns>
    /// A credential for the provider of the request, under the grant its source decides. A call is sent only
    /// with a token: a credential without one fails the call as missing credentials.
    /// </returns>
    /// <exception cref="WorkspaceProviderException">
    /// No credential can be issued for the origin now. The call fails with the message of this exception. A
    /// stated reason of a refused credential, a denied permission or a rate limit decides the kind of that
    /// failure. Otherwise the call fails as unavailable when the failure is
    /// <see cref="WorkspaceProviderFailure.Unavailable"/> and as missing credentials when it is not.
    /// </exception>
    /// <exception cref="OperationCanceledException">The request was cancelled.</exception>
    ValueTask<ProviderCredential> ForOriginAsync(ProviderOriginCredentialRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ValueTask.FromResult(ForHost(request.Provider));
    }

    /// <summary>
    /// Learns that the provider refused a credential this source issued, so a kept token can be dropped.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A transport calls this once, before it reports the failure to its caller, for an answer that refuses the
    /// credential to a request that carried its token: a 401, a 403 that is not a rate limit, and for a hosted
    /// read of Azure DevOps a 203 or a redirect, which is its sign-in answer. The request is not sent again.
    /// </para>
    /// <para>
    /// The call does not say which answer it was. The caller of a hosted read learns that from
    /// <see cref="WorkspaceProviderException.Reason"/>. A 403 can refuse one read while the token is good for
    /// others, so a source drops a kept token on this call and does not retire a connection on it alone.
    /// </para>
    /// <para>
    /// The implementation here does nothing, which suits a source that reads its token anew for every request.
    /// An implementation returns quickly and does not throw.
    /// </para>
    /// </remarks>
    /// <param name="credential">The instance that <see cref="ForConnectionAsync"/> or <see cref="ForOriginAsync"/> returned.</param>
    void Refused(ProviderCredential credential)
    {
    }
}
