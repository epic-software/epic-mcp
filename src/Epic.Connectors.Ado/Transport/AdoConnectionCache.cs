using Epic.Workspace.Contracts;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Keeps one SDK connection per organization address and credential, and keeps a connection alive for as long
/// as an operation leases it.
/// </summary>
/// <remarks>
/// <para>
/// A credential rotation retires the connections of the previous credential. A retired connection is disposed
/// when its last lease ends, so an operation that started before the rotation finishes on its own connection.
/// </para>
/// <para>
/// Every address form of one organization keeps a connection of its own: its two host forms, and each spelling
/// of its name. Operations that alternate between them, for example a checkout with a legacy origin next to
/// the organization from Settings, do not evict one another. The forms come from Settings and from the origins
/// of local checkouts, so their number stays small.
/// </para>
/// <para>
/// Every member is safe to call from any thread.
/// </para>
/// </remarks>
/// <param name="create">Builds the connection of an organization address for a credential that carries a token.</param>
internal sealed class AdoConnectionCache(Func<AdoOrganizationUrl, ProviderCredential, AdoConnectionCache.Entry> create) : IDisposable
{
    private readonly Dictionary<Key, Entry> _connections = [];
    private readonly Lock _gate = new();
    private bool _disposed;

    /// <summary>
    /// Leases the connection of an organization for the credential that is current at this moment.
    /// </summary>
    /// <param name="organization">The admitted organization and its selected host form.</param>
    /// <param name="readCredential">
    /// Reads and admits the current credential. It runs while the cache is locked, so that two operations
    /// around a rotation cannot each retire the connection of the other. It must return a credential with a
    /// token, and may throw to refuse the lease.
    /// </param>
    /// <returns>The connection, the credential it was leased for, and the action that ends the lease.</returns>
    /// <exception cref="ObjectDisposedException">The cache was disposed.</exception>
    internal Lease Open(AdoOrganizationUrl organization, Func<ProviderCredential> readCredential)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ProviderCredential credential = readCredential();
            var key = new Key(organization.Key, organization.Value, credential.Fingerprint);
            if (!_connections.TryGetValue(key, out Entry? entry))
            {
                entry = create(organization, credential);
                _connections.Add(key, entry);
            }

            entry.Retired = false;
            entry.Leases++;
            foreach (Key previous in _connections.Keys
                .Where(previous => previous.Organization == key.Organization && previous.Fingerprint != key.Fingerprint).ToArray())
            {
                Retire(previous, _connections[previous]);
            }

            return new(entry.Connection, credential, () => Release(key, entry));
        }
    }

    /// <summary>
    /// Retires every connection. A leased connection is disposed when its last lease ends.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (Key key in _connections.Keys.ToArray())
            {
                Retire(key, _connections[key]);
            }
        }
    }

    private void Retire(Key key, Entry entry)
    {
        entry.Retired = true;
        if (entry.Leases == 0)
        {
            _connections.Remove(key);
            entry.Dispose();
        }
    }

    private void Release(Key key, Entry entry)
    {
        lock (_gate)
        {
            entry.Leases--;
            if (entry.Leases == 0 && entry.Retired)
            {
                Retire(key, entry);
            }
        }
    }

    /// <summary>
    /// Hands an operation its connection together with the way to give it back.
    /// </summary>
    /// <param name="Connection">The SDK connection, shared with every other lease of the same key.</param>
    /// <param name="Credential">The credential the connection authenticates with.</param>
    /// <param name="Release">Ends the lease. The caller invokes it exactly once.</param>
    internal readonly record struct Lease(VssConnection Connection, ProviderCredential Credential, Action Release);

    /// <summary>
    /// Owns one SDK connection and the handler that authenticates it.
    /// </summary>
    /// <param name="connection">The SDK connection.</param>
    /// <param name="handler">The handler of the connection, disposed together with it.</param>
    internal sealed class Entry(VssConnection connection, VssHttpMessageHandler handler) : IDisposable
    {
        /// <summary>
        /// Gets the SDK connection that the leases share.
        /// </summary>
        internal VssConnection Connection { get; } = connection;

        /// <summary>
        /// Counts the operations that hold this connection. Read and written under the lock of the cache.
        /// </summary>
        internal int Leases { get; set; }

        /// <summary>
        /// Marks a connection of a previous credential. Read and written under the lock of the cache.
        /// </summary>
        internal bool Retired { get; set; }

        /// <inheritdoc />
        public void Dispose()
        {
            Connection.Dispose();
            handler.Dispose();
        }
    }

    private sealed record Key(string Organization, Uri Endpoint, string Fingerprint);
}
