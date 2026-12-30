using System.Diagnostics;
using System.Net;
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
    /// <remarks>
    /// The call is sent with the credential that the source issues for <paramref name="target"/>, under the
    /// grant that credential carries. The source is asked anew for every call and nothing is kept here.
    /// </remarks>
    /// <param name="request">The request to send.</param>
    /// <param name="target">The repository or account the request addresses, and what it does there.</param>
    /// <param name="read">Reads a successful answer.</param>
    /// <param name="expectedFailure">A refusal that is a result instead of a failure, or null.</param>
    /// <param name="cancellationToken">Cancels the call on behalf of the caller.</param>
    internal async Task<TResult> SendAsync<TResult>(
        GitHubRequest request,
        GitHubCredentialTarget target,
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
            ProviderCredential credential = await IssueAsync(target, operation, cancellationToken).ConfigureAwait(false);

            // The source decides the grant for an origin. What is checked here is that the credential is one
            // for GitHub and that its token can be sent.
            if (!credential.IsAdmittedFor(GitHubTransport.CredentialProvider, credential.Grant))
            {
                throw GitHubFailure.UnusableToken();
            }
            if (credential.Secret is null)
            {
                throw GitHubFailure.MissingToken(missingTokenMessage ?? (credential.MissingVariable is { } variable
                    ? $"Set {variable} on the Epic host with repository access. Opening issues needs issue write access."
                    : "No GitHub token is configured."));
            }

            // The reader sees every attempt, so it only notes a refusal. The source learns of it once, for the
            // answer the caller receives.
            bool credentialRefused = false;
            try
            {
                return await transport.SendAsync(request, credential, credential.Grant, operation, activity, async (response, token) =>
                {
                    credentialRefused = false;
                    if (response.IsSuccessStatusCode)
                    {
                        return await read(response, activity, token).ConfigureAwait(false);
                    }

                    PullRequestFailureKind kind = GitHubFailure.Classify(response);

                    // The retry strategy decides on a transient or throttled answer from its status and headers.
                    // Its body stays unread: a body that breaks off would replace that answer with a transport
                    // fault, and the request would go out again before the wait that GitHub asked for.
                    bool statusDecides = ProviderThrottling.IsTransient(response.StatusCode) || ProviderThrottling.IsGitHubThrottle(response);

                    // A 403 that no header explains refuses the credential or is a secondary rate limit. Only
                    // its message tells which, so it is read before the credential is reported as refused.
                    bool forbidden = response.StatusCode == HttpStatusCode.Forbidden;
                    if (!statusDecides && (forbidden || expectedFailure is not null))
                    {
                        string? message = await GitHubJson.ReadErrorMessageAsync(response, request.IsWrite, token).ConfigureAwait(false);
                        if (forbidden && ProviderThrottling.IsGitHubSecondaryLimit(message))
                        {
                            kind = PullRequestFailureKind.RateLimit;
                        }

                        if (expectedFailure?.Matches(new GitHubError(kind, message)) == true)
                        {
                            return expectedFailure.Result;
                        }
                    }

                    credentialRefused = kind is PullRequestFailureKind.Authentication or PullRequestFailureKind.Permission;
                    throw GitHubFailure.FromResponse(response, kind, request.IsWrite, clock.GetUtcNow());
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (PullRequestAccessException) when (credentialRefused)
            {
                // A source that keeps the tokens it issues drops this one, so the next call gets a new token.
                credentials.Refused(credential);
                throw;
            }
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

    /// <summary>
    /// Asks the source for the credential of one call, within the budget of its operation, and reports a
    /// source that issues none in the words of the Reviews contracts.
    /// </summary>
    private async ValueTask<ProviderCredential> IssueAsync(GitHubCredentialTarget target, ProviderOperation operation,
        CancellationToken cancellationToken)
    {
        try
        {
            return await credentials.ForOriginAsync(new(GitHubTransport.CredentialProvider, target.Origin, target.Access), operation.Token)
                .ConfigureAwait(false);
        }
        catch (WorkspaceProviderException failure)
        {
            // The message of the source is written for a caller. Its cause stays with the source.
            throw failure.Reason switch
            {
                WorkspaceProviderUnavailableReason.CredentialRefused =>
                    new PullRequestAccessException(failure.Message, PullRequestFailureKind.Authentication),
                WorkspaceProviderUnavailableReason.PermissionDenied =>
                    new PullRequestAccessException(failure.Message, PullRequestFailureKind.Permission),
                WorkspaceProviderUnavailableReason.RateLimited =>
                    new PullRequestAccessException(failure.Message, PullRequestFailureKind.RateLimit),
                _ => GitHubFailure.NoCredential(failure.Message, failure.Failure == WorkspaceProviderFailure.Unavailable)
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Nothing was sent, so the caller gets its own token back.
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw GitHubFailure.NoCredential("No GitHub credential was issued in time. Try again later.", isTransient: true);
        }
    }
}
