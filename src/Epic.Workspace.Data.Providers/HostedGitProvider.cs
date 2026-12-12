using System.Collections.Concurrent;
using System.Text.Json;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Hides provider routing and object formats from the evidence reader.
/// </summary>
internal interface IHostedGitProvider
{
    /// <summary>
    /// Lists each repository the admitted provider endpoint can discover through this connection.
    /// </summary>
    Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken);
    /// <summary>
    /// Resolves an authored locator through the selected connection.
    /// </summary>
    Task<ResolvedHostedRepository> FindAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken);
    /// <summary>
    /// Resolves the stable repository ID after a name or locator change.
    /// </summary>
    Task<ResolvedHostedRepository> FindByIdAsync(WorkspaceProviderConnection connection, string repositoryId, CancellationToken cancellationToken);
    /// <summary>
    /// Checks current code-read access independently of retained data.
    /// </summary>
    Task VerifyReadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, CancellationToken cancellationToken);
    /// <summary>
    /// Supplies the repository's browser routes from its verified metadata.
    /// </summary>
    HostedRepositoryBrowserAddress BrowserAddress(WorkspaceProviderConnection connection, ResolvedHostedRepository repository);
    /// <summary>
    /// Looks for the exact commit through the repository's native ID.
    /// </summary>
    /// <returns>A confirmed match, or null when the provider reports the commit absent or hidden.</returns>
    /// <exception cref="WorkspaceProviderException">The request failed or the response did not confirm the requested commit.</exception>
    Task<HostedCommitMatch?> VerifyCommitAsync(WorkspaceProviderConnection connection, string nativeRepositoryId, string commit, CancellationToken cancellationToken);
    /// <summary>
    /// Records hosted commits and unambiguous merged pull requests for the displayed history.
    /// </summary>
    Task ReadActivityAsync(WorkspaceProviderConnection connection, HostedRemoteIdentity repository, string branch,
        IReadOnlyList<GitObjectId> commits, HostedGitActivity activity, CancellationToken cancellationToken);
    /// <summary>
    /// Reads a fully qualified branch and verifies the returned reference.
    /// </summary>
    Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string reference, CancellationToken cancellationToken);
    /// <summary>
    /// Reads a single file and its last change starting from the pinned commit.
    /// </summary>
    /// <param name="connection">The normalized provider connection.</param>
    /// <param name="repository">The repository resolved through that connection.</param>
    /// <param name="commit">The full ID of the pinned commit.</param>
    /// <param name="path">The forward-slash path of the file in the repository.</param>
    /// <param name="sizeLimit">The largest file accepted, in bytes.</param>
    /// <param name="objects">The objects already read in this inspection. Pass one instance for all its files.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    Task<GitFileAtCommit> ReadFileAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit, string path,
        int sizeLimit, GitObjectMemo objects, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps confirmed observations when one optional provider read or the remaining lookup budget fails.
/// </summary>
internal sealed class HostedGitActivity
{
    private readonly ConcurrentDictionary<string, int?> _commits = new(StringComparer.Ordinal);
    private int _incomplete;

    internal IReadOnlyDictionary<string, int?> Commits => _commits;
    internal bool Incomplete => Volatile.Read(ref _incomplete) != 0;

    internal bool HasCommit(string hash) => _commits.ContainsKey(hash);

    internal void RecordCommit(string hash, int? pull = null) =>
        _commits.AddOrUpdate(hash, pull, (_, previous) => previous ?? pull);

    internal void MarkIncomplete() => Interlocked.Exchange(ref _incomplete, 1);

    internal Task ReadEachAsync<T>(IEnumerable<T> inputs, Func<T, CancellationToken, ValueTask> read,
        CancellationToken cancellationToken, Action<T>? onFailure = null) =>
        Parallel.ForEachAsync(inputs, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
            async (input, token) =>
            {
                try
                {
                    await read(input, token).ConfigureAwait(false);
                }
                catch (WorkspaceProviderException)
                {
                    token.ThrowIfCancellationRequested();
                    if (onFailure is null)
                    {
                        MarkIncomplete();
                    }
                    else
                    {
                        onFailure(input);
                    }
                }
            });
}

/// <summary>
/// Supplies exact Git blob bytes alongside the file's change identity.
/// </summary>
internal sealed record GitFileAtCommit(byte[] Bytes, string LastChange);

/// <summary>
/// Remembers the immutable Git objects read during one inspection of one repository.
/// </summary>
/// <remarks>
/// Keys name objects by their content hash, so a remembered object cannot go stale. An instance belongs
/// to one inspection and one repository, is used by one caller at a time and is not safe for concurrent use.
/// </remarks>
internal sealed class GitObjectMemo
{
    private readonly Dictionary<string, JsonElement> _objects = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns the remembered object, or reads and remembers it.
    /// </summary>
    /// <param name="key">The kind and content hash of the object, for example <c>tree:abc</c>.</param>
    /// <param name="read">Reads the object from the provider. A failed read is not remembered.</param>
    internal async Task<JsonElement> GetAsync(string key, Func<Task<JsonElement>> read)
    {
        if (!_objects.TryGetValue(key, out JsonElement found))
        {
            found = await read().ConfigureAwait(false);
            _objects[key] = found;
        }

        return found;
    }
}

/// <summary>
/// Keeps provider JSON failures at the transport boundary.
/// </summary>
internal static class HostedGitJson
{
    /// <summary>
    /// Returns a required string from a provider object.
    /// </summary>
    internal static string Text(JsonElement value, string name)
    {
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property)
            && property.ValueKind == JsonValueKind.String && property.GetString() is { Length: > 0 } text)
        {
            return text;
        }

        throw WorkspaceProviderException.InvalidMetadata("The provider returned incomplete repository metadata.");
    }

    /// <summary>
    /// Requires a complete Git object ID before it enters a provider route.
    /// </summary>
    internal static string ObjectId(JsonElement value, string name)
    {
        string id = Text(value, name);
        return GitObjectId.IsFull(id) ? id.ToLowerInvariant()
            : throw WorkspaceProviderException.InvalidMetadata("The provider returned an invalid Git object identity.");
    }

    /// <summary>
    /// Confirms that the returned commit is the one the caller requested.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">The returned object ID is missing, malformed or different.</exception>
    internal static void RequireCommit(JsonElement value, string name, string expected, string providerName)
    {
        if (ObjectId(value, name) != expected)
        {
            throw WorkspaceProviderException.Unavailable($"{providerName} returned a different commit.");
        }
    }

    /// <summary>
    /// Reads an optional browser URL, discarding malformed link metadata after commit verification succeeds.
    /// </summary>
    internal static Uri? ReadCommitUrl(JsonElement commit, string propertyName)
    {
        if (!commit.TryGetProperty(propertyName, out JsonElement property) || property.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? value;
        try
        {
            value = property.GetString();
        }
        catch (InvalidOperationException error) when (error is not ObjectDisposedException)
        {
            // An undecodable URL cannot undo the independent verification of the commit ID.
            return null;
        }

        return Uri.TryCreate(value, UriKind.Absolute, out Uri? url) ? url : null;
    }

    /// <summary>
    /// Requires an object member in the provider response.
    /// </summary>
    internal static JsonElement Member(JsonElement value, string name)
    {
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property))
        {
            return property;
        }

        throw WorkspaceProviderException.InvalidMetadata("The provider returned incomplete repository metadata.");
    }

    /// <summary>
    /// Validates the shape of a collection before an adapter enumerates it.
    /// </summary>
    internal static JsonElement.ArrayEnumerator Array(JsonElement value, string name) => Array(Member(value, name));

    /// <summary>
    /// Validates a response whose root is a collection.
    /// </summary>
    internal static JsonElement.ArrayEnumerator Array(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array ? value.EnumerateArray()
            : throw WorkspaceProviderException.InvalidMetadata("The provider returned an invalid metadata collection.");

    /// <summary>
    /// Reads a provider flag when present, without interpreting an invalid flag as false.
    /// </summary>
    internal static bool Flag(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw WorkspaceProviderException.InvalidMetadata("The provider returned invalid repository metadata.");
        }

        return value.TryGetProperty(name, out JsonElement flag) ? flag.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw WorkspaceProviderException.InvalidMetadata("The provider returned an invalid metadata flag.")
        } : false;
    }

    /// <summary>
    /// Returns the first entry of a capped history response.
    /// </summary>
    internal static JsonElement First(JsonElement values)
    {
        if (values.ValueKind == JsonValueKind.Array && values.GetArrayLength() != 0)
        {
            return values[0];
        }

        throw WorkspaceProviderException.Unavailable("The provider did not return verifiable file history.");
    }
}
