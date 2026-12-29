using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization.Metadata;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.GitHub.Transport.Rest;

/// <summary>
/// One page of a REST answer with the continuation headers that came with it.
/// </summary>
internal sealed record RestPage<T>(T Data, IReadOnlyList<string> Links);

/// <summary>
/// Reads and writes GitHub REST resources. Its callers choose the route and the JSON type information.
/// </summary>
/// <remarks>
/// A collection is read to its last page, and a continuation is followed only where <see cref="RestLinkPager"/>
/// can verify it. A write is dispatched once. Every request asks for the credential of the repository its
/// route lies in: a collection is pull request evidence, and a single read or a write says what it is.
/// </remarks>
internal sealed class GitHubRestClient
{
    private readonly GitHubApiConnection _connection;

    /// <summary>
    /// Shares the authenticated connection of the connector.
    /// </summary>
    internal GitHubRestClient(GitHubApiConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        _connection = connection;
    }

    /// <summary>
    /// Keeps all REST calls of a service operation on the same budget.
    /// </summary>
    internal Task<T> RunAsync<T>(Func<Task<T>> run, CancellationToken cancellationToken) => _connection.RunAsync(run, cancellationToken);

    /// <summary>
    /// Shares the operation budget between a write and the requests that admit it.
    /// </summary>
    internal Task RunAsync(Func<Task> run, CancellationToken cancellationToken) => _connection.RunAsync(run, cancellationToken);

    /// <summary>
    /// Reads one resource.
    /// </summary>
    /// <param name="route">The resource, in a repository.</param>
    /// <param name="access">What the read is: pull request evidence, or the identity of the repository.</param>
    /// <param name="typeInfo">The JSON type information of the resource.</param>
    /// <param name="cancellationToken">Cancels the read on behalf of the caller.</param>
    internal Task<T> GetAsync<T>(GitHubRoute route, ProviderAccessKind access, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken) =>
        _connection.SendAsync(
            GitHubRequest.Read(route),
            Target(route, access),
            (response, activity, deadline) => GitHubJson.ReadAsync(response, typeInfo, isWrite: false, activity, deadline),
            expectedFailure: null,
            cancellationToken);

    /// <summary>
    /// Reads every page of a collection in a repository whose id is known.
    /// </summary>
    internal async Task<IReadOnlyList<T>> ListAsync<T>(
        GitHubRoute route,
        JsonTypeInfo<T[]> typeInfo,
        long repositoryId,
        CancellationToken cancellationToken)
    {
        var items = new List<T>();

        await foreach (T[] page in PagesAsync(new RestLinkPager(route, repositoryId), typeInfo, cancellationToken).ConfigureAwait(false))
        {
            Add(items, page);
        }

        return items;
    }

    /// <summary>
    /// Reads every page of a collection and learns the repository from its items, which must all agree.
    /// </summary>
    /// <param name="route">The collection, without paging parameters.</param>
    /// <param name="typeInfo">The JSON type information of one page.</param>
    /// <param name="readRepositoryId">Reads the repository id that an item reports.</param>
    /// <param name="cancellationToken">Cancels the read on behalf of the caller.</param>
    internal async Task<IReadOnlyList<T>> ListAsync<T>(
        GitHubRoute route,
        JsonTypeInfo<T[]> typeInfo,
        Func<T, long?> readRepositoryId,
        CancellationToken cancellationToken)
    {
        var items = new List<T>();
        var pager = new RestLinkPager(route);

        await foreach (T[] page in PagesAsync(pager, typeInfo, cancellationToken).ConfigureAwait(false))
        {
            Add(items, page);

            foreach (T item in page)
            {
                pager.ConfirmRepository(readRepositoryId(item));
            }
        }

        return items;
    }

    /// <summary>
    /// Reads every page of a collection, or returns nothing when GitHub refuses it in a way the caller expects.
    /// </summary>
    /// <param name="route">The collection, without paging parameters.</param>
    /// <param name="typeInfo">The JSON type information of one page.</param>
    /// <param name="repositoryId">The repository the collection belongs to.</param>
    /// <param name="isExpectedRefusal">Decides from the failure kind and GitHub's message whether the refusal is expected.</param>
    /// <param name="cancellationToken">Cancels the read on behalf of the caller.</param>
    internal async Task<IReadOnlyList<T>?> ListUnlessAsync<T>(
        GitHubRoute route,
        JsonTypeInfo<T[]> typeInfo,
        long repositoryId,
        Func<GitHubError, bool> isExpectedRefusal,
        CancellationToken cancellationToken)
    {
        var items = new List<T>();
        var pager = new RestLinkPager(route, repositoryId);
        var expected = new GitHubExpectedFailure<RestPage<T[]>?>(isExpectedRefusal, null);

        while (pager.Next is { } page)
        {
            RestPage<T[]>? answer = await _connection.SendAsync<RestPage<T[]>?>(
                GitHubRequest.Read(page),
                Target(page, ProviderAccessKind.Reviews),
                async (response, activity, deadline) => await ReadPageAsync(response, typeInfo, activity, deadline).ConfigureAwait(false),
                expected,
                cancellationToken).ConfigureAwait(false);

            if (answer is null)
            {
                return null;
            }

            Add(items, answer.Data);
            pager.Advance(answer.Links);
        }

        return items;
    }

    /// <summary>
    /// Reads a collection whose pages are objects, one page at a time, in a repository whose id is known.
    /// </summary>
    internal IAsyncEnumerable<TPage> PagesAsync<TPage>(
        GitHubRoute route,
        JsonTypeInfo<TPage> typeInfo,
        long repositoryId,
        CancellationToken cancellationToken) =>
        PagesAsync(new RestLinkPager(route, repositoryId), typeInfo, cancellationToken);

    /// <summary>
    /// Dispatches a write once and reads its answer.
    /// </summary>
    /// <param name="method">The method of the write.</param>
    /// <param name="route">The resource, in a repository.</param>
    /// <param name="access">What the write is: a pull request comment or an issue.</param>
    /// <param name="body">The body to send.</param>
    /// <param name="bodyInfo">The JSON type information of the body.</param>
    /// <param name="answerInfo">The JSON type information of the answer.</param>
    /// <param name="cancellationToken">Cancels the write on behalf of the caller until it is sent.</param>
    internal Task<T> WriteAsync<T, TBody>(
        HttpMethod method,
        GitHubRoute route,
        ProviderAccessKind access,
        TBody body,
        JsonTypeInfo<TBody> bodyInfo,
        JsonTypeInfo<T> answerInfo,
        CancellationToken cancellationToken) =>
        _connection.SendAsync(
            new GitHubRequest(method, route, IsWrite: true, () => GitHubJson.Write(body, bodyInfo)),
            Target(route, access),
            (response, activity, deadline) => GitHubJson.ReadAsync(response, answerInfo, isWrite: true, activity, deadline),
            expectedFailure: null,
            cancellationToken);

    /// <summary>
    /// Deletes a resource. A successful answer has no body to read.
    /// </summary>
    /// <param name="route">The resource, in a repository.</param>
    /// <param name="access">What the write is: a pull request comment or an issue.</param>
    /// <param name="cancellationToken">Cancels the write on behalf of the caller until it is sent.</param>
    internal Task DeleteAsync(GitHubRoute route, ProviderAccessKind access, CancellationToken cancellationToken) =>
        _connection.SendAsync(
            new GitHubRequest(HttpMethod.Delete, route, IsWrite: true),
            Target(route, access),
            static (_, _, _) => Task.FromResult(true),
            expectedFailure: null,
            cancellationToken);

    /// <summary>
    /// Moves to the next page only after the caller has seen the current one, so the caller can confirm the
    /// repository before a continuation is checked.
    /// </summary>
    private async IAsyncEnumerable<TPage> PagesAsync<TPage>(
        RestLinkPager pager,
        JsonTypeInfo<TPage> typeInfo,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (pager.Next is { } page)
        {
            RestPage<TPage> answer = await _connection.SendAsync(
                GitHubRequest.Read(page),
                Target(page, ProviderAccessKind.Reviews),
                (response, activity, deadline) => ReadPageAsync(response, typeInfo, activity, deadline),
                expectedFailure: null,
                cancellationToken).ConfigureAwait(false);

            yield return answer.Data;

            pager.Advance(answer.Links);
        }
    }

    /// <summary>
    /// Names the repository of a route as the one whose credential the request is sent with. Every route of
    /// <see cref="GitHubRoutes"/> inside a repository carries it, and a page keeps the one of its collection.
    /// </summary>
    private static GitHubCredentialTarget Target(GitHubRoute route, ProviderAccessKind access) =>
        route.RepositoryAddress is { } repository
            ? new(repository.CredentialOrigin, access)
            : throw new InvalidOperationException("A REST request needs a route that lies in a repository.");

    private static async Task<RestPage<T>> ReadPageAsync<T>(
        HttpResponseMessage response,
        JsonTypeInfo<T> typeInfo,
        Activity? activity,
        CancellationToken cancellationToken)
    {
        T data = await GitHubJson.ReadAsync(response, typeInfo, isWrite: false, activity, cancellationToken).ConfigureAwait(false);
        string[] links = response.Headers.TryGetValues("Link", out IEnumerable<string>? values) ? [.. values] : [];
        return new RestPage<T>(data, links);
    }

    private static void Add<T>(List<T> items, T[] page)
    {
        foreach (T item in page)
        {
            if (item is null)
            {
                throw GitHubFailure.InvalidResponse();
            }

            items.Add(item);
        }
    }
}
