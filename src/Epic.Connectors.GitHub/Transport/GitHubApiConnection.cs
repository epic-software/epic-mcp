using System.Diagnostics;
using Epic.Providers.Http;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Translates GitHub responses into the Reviews contracts while the transport owns the send.
/// </summary>
internal sealed class GitHubApiConnection(GitHubTransport transport, IProviderCredentials credentials,
    string? missingTokenMessage, TimeProvider clock)
{
    private static readonly TimeSpan s_operationBudget = TimeSpan.FromSeconds(100);
    private readonly AsyncLocal<ProviderOperation?> _current = new();

    /// <summary>
    /// Gives all requests of one connector operation the same budget, including parallel reads and pagination.
    /// </summary>
    internal async Task<TResult> RunAsync<TResult>(Func<Task<TResult>> run, CancellationToken cancellationToken)
    {
        using var operation = new ProviderOperation(clock, s_operationBudget, cancellationToken);
        ProviderOperation? previous = _current.Value;
        _current.Value = operation;
        try
        {
            return await run().ConfigureAwait(false);
        }
        finally
        {
            _current.Value = previous;
        }
    }

    /// <summary>
    /// Gives a connector write and its admission reads one budget.
    /// </summary>
    internal Task RunAsync(Func<Task> run, CancellationToken cancellationToken) => RunAsync(async () =>
    {
        await run().ConfigureAwait(false);
        return true;
    }, cancellationToken);

    /// <summary>
    /// Runs one Reviews call and classifies its final response.
    /// </summary>
    internal async Task<TResult> SendAsync<TResult>(
        GitHubRequest request,
        Func<HttpResponseMessage, Activity?, CancellationToken, Task<TResult>> read,
        GitHubExpectedFailure<TResult>? expectedFailure,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using Activity? activity = GitHubDiagnostics.Start(request);
        using ProviderOperation? owned = _current.Value is null ? new ProviderOperation(clock, s_operationBudget, cancellationToken) : null;
        ProviderOperation operation = _current.Value ?? owned!;
        try
        {
            ProviderCredential credential = credentials.ForHost(GitHubTransport.CredentialProvider);
            if (!credential.IsAdmittedFor(GitHubTransport.CredentialProvider, ProviderGrant.Host))
            {
                throw GitHubFailure.UnusableToken();
            }
            if (credential.Secret is null)
            {
                throw GitHubFailure.MissingToken(missingTokenMessage ?? (credential.MissingVariable is { } variable
                    ? $"Set {variable} on the Epic host with repository access. Opening issues needs issue write access."
                    : "No GitHub token is configured."));
            }

            return await transport.SendAsync(request, credential, ProviderGrant.Host, operation, activity, async (response, token) =>
            {
                if (response.IsSuccessStatusCode)
                {
                    return await read(response, activity, token).ConfigureAwait(false);
                }

                PullRequestFailureKind kind = GitHubFailure.Classify(response);

                // The retry strategy decides on a transient or throttled answer from its status and headers.
                // Its body stays unread: a body that breaks off would replace that answer with a transport
                // fault, and the request would go out again before the wait that GitHub asked for.
                bool statusDecides = ProviderThrottling.IsTransient(response.StatusCode) || ProviderThrottling.IsGitHubThrottle(response);
                if (expectedFailure is not null && !statusDecides)
                {
                    string? message = await GitHubJson.ReadErrorMessageAsync(response, token).ConfigureAwait(false);
                    if (expectedFailure.Matches(new GitHubError(kind, message)))
                    {
                        return expectedFailure.Result;
                    }
                }

                throw GitHubFailure.FromResponse(response, kind, request.IsWrite, clock.GetUtcNow());
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (PullRequestAccessException failure)
        {
            GitHubDiagnostics.RecordFailure(activity, failure.Kind);
            throw;
        }
        catch (ProviderUnreachableException failure)
        {
            throw GitHubFailure.Unreachable(request.IsWrite && failure.RequestDispatched);
        }
    }
}
