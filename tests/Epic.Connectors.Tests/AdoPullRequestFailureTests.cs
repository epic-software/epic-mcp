using System.Net;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins how every Azure DevOps operation reports a failure: translated, unchanged or cancelled.
/// </summary>
[Trait("Requirement", "ado-pull-request-adapters")]
public sealed class AdoPullRequestFailureTests
{
    /// <summary>
    /// Maps each provider failure to its recovery kind, without attaching the cause and without provider text
    /// anywhere in the failure.
    /// </summary>
    /// <remarks>
    /// Every row runs all failures from <c>ProviderFailures</c> against one operation. A write is dispatched
    /// exactly once. The failure says that it may have completed, as a fact and in its message, only when its
    /// outcome is unknown: no answer, a server error or a malformed answer. A refusal such as "not found" means
    /// it was not applied.
    /// </remarks>
    [Theory]
    [InlineData("list")]
    [InlineData("get")]
    [InlineData("details")]
    [InlineData("policy")]
    [InlineData("connect")]
    [InlineData("post")]
    [InlineData("reply")]
    [InlineData("edit")]
    [InlineData("delete")]
    public async Task Operations_ReportRecoveryKindWithoutProviderCauseOrText(string operation)
    {
        foreach ((Exception cause, PullRequestFailureKind expected) in ProviderFailures())
        {
            using var api = new AdoTestApi();

            PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
                InvokeAsync(api, operation, cause, CancellationToken.None));

            Assert.Equal(expected, failure.Kind);
            Assert.Null(failure.InnerException);
            Assert.DoesNotContain("test-token", failure.ToString(), StringComparison.Ordinal);
            Assert.True(Assert.Single(api.Connections).IsDisposed);
            int writes = api.Git.CreatedThreads.Count + api.Git.CreatedComments.Count
                + api.Git.UpdatedComments.Count + api.Git.DeletedComments.Count;
            bool isWrite = operation is "post" or "reply" or "edit" or "delete";
            Assert.Equal(isWrite ? 1 : 0, writes);
            Assert.Equal(isWrite && LeavesOutcomeUnknown(cause, expected), failure.WriteMayHaveCompleted);
            Assert.Equal(failure.WriteMayHaveCompleted,
                failure.Message.Contains("may have completed", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// Leaves no doubt about a write when the provider fails before the write is sent: while the client is
    /// opened or while the pull request is read. Nothing was written, so the failure does not say that a write
    /// may have completed, whatever the provider answered.
    /// </summary>
    [Theory]
    [InlineData("post")]
    [InlineData("reply")]
    [InlineData("edit")]
    [InlineData("delete")]
    public async Task Writes_LeaveNoDoubtWhenTheProviderFailsBeforeTheWriteIsSent(string operation)
    {
        foreach (bool whileConnecting in new[] { true, false })
        {
            foreach ((Exception cause, PullRequestFailureKind expected) in ProviderFailures())
            {
                using var api = new AdoTestApi();
                if (whileConnecting)
                {
                    api.ClientFailure = cause;
                }
                else
                {
                    api.Git.Failure = cause;
                    api.Git.FailureAt = "Read";
                }

                PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
                    WriteAsync(api, operation, CancellationToken.None));

                Assert.Equal(expected, failure.Kind);
                Assert.False(failure.WriteMayHaveCompleted);
                Assert.DoesNotContain("may have completed", failure.Message, StringComparison.Ordinal);
                Assert.Equal(0, api.Git.CreatedThreads.Count + api.Git.CreatedComments.Count
                    + api.Git.UpdatedComments.Count + api.Git.DeletedComments.Count);
                Assert.True(Assert.Single(api.Connections).IsDisposed);
            }
        }
    }

    /// <summary>
    /// Lets programming errors through untranslated and still disposes the connection.
    /// </summary>
    [Theory]
    [InlineData("list")]
    [InlineData("get")]
    [InlineData("details")]
    [InlineData("policy")]
    [InlineData("connect")]
    [InlineData("post")]
    [InlineData("reply")]
    [InlineData("edit")]
    [InlineData("delete")]
    public async Task Operations_LeaveProgrammingErrorsUnchangedAndDisposeConnection(string operation)
    {
        foreach (Exception cause in new Exception[] { new InvalidOperationException("Bug"), new NullReferenceException("Bug") })
        {
            using var api = new AdoTestApi();

            Exception? failure = await Record.ExceptionAsync(() => InvokeAsync(api, operation, cause, CancellationToken.None));

            Assert.Same(cause, failure);
            Assert.True(Assert.Single(api.Connections).IsDisposed);
        }
    }

    /// <summary>
    /// Surfaces the caller's own token when it fires during a provider read, with no write dispatched.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Operations_PreserveCallerCancellationDuringProviderRead(bool write)
    {
        using var api = new AdoTestApi();
        using var cancellation = new CancellationTokenSource();
        api.Signal = cancellation.Token;
        api.Git.OnCall = operation =>
        {
            if (operation == "Read")
            {
                cancellation.Cancel();
            }
        };

        OperationCanceledException failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            write
                ? api.CreateComments().PostAsync(AdoTestApi.Origin, AdoTestApi.Identity, "Body", null, cancellation.Token)
                : api.CreateQueries().GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Empty(api.Git.CreatedThreads);
        Assert.True(Assert.Single(api.Connections).IsDisposed);
    }

    private static bool LeavesOutcomeUnknown(Exception cause, PullRequestFailureKind kind)
    {
        HttpStatusCode? status = cause switch
        {
            HttpRequestException request => request.StatusCode,
            VssServiceResponseException response => response.HttpStatusCode,
            _ => null
        };

        return kind is PullRequestFailureKind.InvalidResponse
            || (kind is PullRequestFailureKind.Unavailable && (status is null || (int)status >= 500));
    }

    private static Task InvokeAsync(AdoTestApi api, string operation, Exception cause, CancellationToken cancellationToken)
    {
        api.Git.Failure = cause;
        api.Git.FailureAt = operation switch
        {
            "list" => "List",
            "post" => "Post",
            "reply" => "Reply",
            "edit" => "Edit",
            "delete" => "Delete",
            _ => "Read"
        };

        if (operation == "connect")
        {
            api.ClientFailure = cause;
        }

        if (operation == "policy")
        {
            api.Git.Failure = null;
            api.Policies.Failure = cause;
        }

        return operation switch
        {
            "list" => api.CreateQueries().ListActiveAsync(AdoTestApi.Origin, cancellationToken),
            "get" or "connect" => api.CreateQueries().GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellationToken),
            "details" or "policy" => api.CreateQueries().GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellationToken),
            _ => WriteAsync(api, operation, cancellationToken)
        };
    }

    private static Task WriteAsync(AdoTestApi api, string operation, CancellationToken cancellationToken)
    {
        var target = new CommentReferenceDto(AdoTestApi.Identity, CommentKind.General, "7", "10");
        return operation switch
        {
            "post" => api.CreateComments().PostAsync(AdoTestApi.Origin, AdoTestApi.Identity, "Body", null, cancellationToken),
            "reply" => api.CreateComments().ReplyAsync(AdoTestApi.Origin, target, "Reply", cancellationToken),
            "edit" => api.CreateComments().EditAsync(AdoTestApi.Origin, target, "Edit", cancellationToken),
            "delete" => api.CreateComments().DeleteAsync(AdoTestApi.Origin, target, cancellationToken),
            _ => throw new ArgumentException("Unknown operation.", nameof(operation))
        };
    }

    private static IEnumerable<(Exception Cause, PullRequestFailureKind Kind)> ProviderFailures()
    {
        (HttpStatusCode Status, PullRequestFailureKind Kind)[] responses =
        [
            (HttpStatusCode.Unauthorized, PullRequestFailureKind.Authentication),
            (HttpStatusCode.Forbidden, PullRequestFailureKind.Permission),
            (HttpStatusCode.TooManyRequests, PullRequestFailureKind.RateLimit),
            (HttpStatusCode.BadRequest, PullRequestFailureKind.Validation),
            (HttpStatusCode.UnprocessableEntity, PullRequestFailureKind.Validation),
            (HttpStatusCode.NotFound, PullRequestFailureKind.Unavailable),
            (HttpStatusCode.ServiceUnavailable, PullRequestFailureKind.Unavailable)
        ];
        foreach ((HttpStatusCode status, PullRequestFailureKind kind) in responses)
        {
            yield return (new HttpRequestException("test-token", null, status), kind);
            yield return (new VssServiceResponseException(status, "test-token", null!), kind);
        }

        yield return (new VssAuthenticationException("test-token"), PullRequestFailureKind.Authentication);
        yield return (new VssUnauthorizedException("test-token"), PullRequestFailureKind.Authentication);
        yield return (new VssServiceException("test-token"), PullRequestFailureKind.Unavailable);
        yield return (new OperationCanceledException("Provider timeout"), PullRequestFailureKind.Unavailable);
        yield return (new Newtonsoft.Json.JsonReaderException("test-token"), PullRequestFailureKind.InvalidResponse);
        yield return (new System.Text.Json.JsonException("test-token"), PullRequestFailureKind.InvalidResponse);
    }
}
