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

    /// <summary>
    /// Runs one Reviews call and classifies its final response.
    /// </summary>
    internal async Task<TResult> SendAsync<TResult>(
        GitHubRequest request,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> read,
        GitHubExpectedFailure<TResult>? expectedFailure,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using Activity? activity = GitHubDiagnostics.Start(request);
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

            return await transport.SendAsync(request, credential, ProviderGrant.Host, s_operationBudget, activity, async (response, token) =>
            {
                if (response.IsSuccessStatusCode)
                {
                    return await read(response, token).ConfigureAwait(false);
                }

                PullRequestFailureKind kind = GitHubFailure.Classify(response);
                if (expectedFailure is not null)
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
