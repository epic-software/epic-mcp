using System.Net;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// The promises of the Reviews pull request ports that hold for every provider.
/// </summary>
/// <remarks>
/// Each connector inherits these tests and runs them against its own in-memory provider, so a new connector
/// has to keep the same promises before Reviews can route to it. What only one provider does stays in the
/// tests of that provider.
/// </remarks>
public abstract class PullRequestConnectorContract
{
    internal abstract ConnectorHarness CreateHarness();

    /// <summary>
    /// Returns the identity that was asked for from the list, the preview and the detail.
    /// </summary>
    [Fact]
    public async Task Queries_ReturnTheIdentityTheyWereAskedFor()
    {
        using ConnectorHarness provider = CreateHarness();

        PullRequestPreviewDto listed = Assert.Single(await provider.Queries.ListActiveAsync(provider.Origin, CancellationToken.None));
        PullRequestPreviewDto selected = await provider.Queries.GetAsync(provider.Origin, provider.Identity, CancellationToken.None);
        (PullRequestSnapshotDto observation, _) = await provider.Queries.GetDetailsAsync(provider.Origin, provider.Identity, CancellationToken.None);

        Assert.Equal(provider.Identity, listed.Observation.Identity);
        Assert.Equal(provider.Identity, selected.Observation.Identity);
        Assert.Equal(provider.Identity, observation.Identity);
    }

    /// <summary>
    /// Posts a general comment with one write and returns a reference to it on the same pull request.
    /// </summary>
    [Fact]
    public async Task Comments_PostAGeneralCommentAndReturnItsReference()
    {
        using ConnectorHarness provider = CreateHarness();

        CommentReferenceDto posted = await provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None);

        Assert.Equal(provider.Identity, posted.PullRequest);
        Assert.Equal(CommentKind.General, posted.Kind);
        Assert.False(string.IsNullOrWhiteSpace(posted.CommentId));
        Assert.Equal(1, provider.Writes);
    }

    /// <summary>
    /// Refuses an origin of another provider as invalid input, before credentials are read or the provider is
    /// reached.
    /// </summary>
    [Fact]
    public async Task Operations_RefuseAnOriginOfAnotherProviderBeforeCredentials()
    {
        using ConnectorHarness provider = CreateHarness();
        Func<Task>[] operations =
        [
            () => provider.Queries.ListActiveAsync(provider.ForeignOrigin, CancellationToken.None),
            () => provider.Queries.GetAsync(provider.ForeignOrigin, provider.Identity, CancellationToken.None),
            () => provider.Queries.GetDetailsAsync(provider.ForeignOrigin, provider.Identity, CancellationToken.None),
            () => provider.Comments.PostAsync(provider.ForeignOrigin, provider.Identity, "Body", null, CancellationToken.None)
        ];

        foreach (Func<Task> operation in operations)
        {
            PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(operation);
            Assert.Equal(PullRequestFailureKind.Validation, failure.Kind);
        }

        Assert.Equal(0, provider.CredentialReads);
        Assert.Equal(0, provider.ProviderCalls);
    }

    /// <summary>
    /// Refuses a missing, non-positive, overflowing or non-numeric reference as invalid input, before
    /// credentials are read or the provider is reached.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("number:0")]
    [InlineData("number:2147483648")]
    [InlineData("external:42")]
    public async Task Operations_RefuseAnUnusableReferenceBeforeCredentials(string? reference)
    {
        using ConnectorHarness provider = CreateHarness();
        PullRequestLocatorDto identity = provider.Identity with { Reference = reference! };
        Func<Task>[] operations =
        [
            () => provider.Queries.GetAsync(provider.Origin, identity, CancellationToken.None),
            () => provider.Queries.GetDetailsAsync(provider.Origin, identity, CancellationToken.None),
            () => provider.Comments.PostAsync(provider.Origin, identity, "Body", null, CancellationToken.None)
        ];

        foreach (Func<Task> operation in operations)
        {
            PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(operation);
            Assert.Equal(PullRequestFailureKind.Validation, failure.Kind);
        }

        Assert.Equal(0, provider.CredentialReads);
        Assert.Equal(0, provider.ProviderCalls);
    }

    /// <summary>
    /// Reports an identity mismatch for a well-formed identity of another organization than the origin, before
    /// credentials are read or the provider is reached.
    /// </summary>
    [Fact]
    public async Task Operations_RejectAnIdentityOfAnotherOrganizationBeforeCredentials()
    {
        using ConnectorHarness provider = CreateHarness();
        PullRequestLocatorDto identity = provider.IdentityOfAnotherOrganization;
        Func<Task>[] operations =
        [
            () => provider.Queries.GetAsync(provider.Origin, identity, CancellationToken.None),
            () => provider.Queries.GetDetailsAsync(provider.Origin, identity, CancellationToken.None),
            () => provider.Comments.PostAsync(provider.Origin, identity, "Body", null, CancellationToken.None)
        ];

        foreach (Func<Task> operation in operations)
        {
            PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(operation);
            Assert.Equal(PullRequestFailureKind.IdentityMismatch, failure.Kind);
        }

        Assert.Equal(0, provider.CredentialReads);
        Assert.Equal(0, provider.ProviderCalls);
    }

    /// <summary>
    /// Rejects empty comment text as an argument error in every operation that takes text, before credentials
    /// are read or the provider is reached.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Comments_RejectEmptyTextBeforeCredentials(string content)
    {
        using ConnectorHarness provider = CreateHarness();
        Func<Task>[] operations =
        [
            () => provider.Comments.PostAsync(provider.Origin, provider.Identity, content, null, CancellationToken.None),
            () => provider.Comments.ReplyAsync(provider.Origin, provider.Comment, content, CancellationToken.None),
            () => provider.Comments.EditAsync(provider.Origin, provider.Comment, content, CancellationToken.None)
        ];

        foreach (Func<Task> operation in operations)
        {
            await Assert.ThrowsAsync<ArgumentException>(operation);
        }

        Assert.Equal(0, provider.CredentialReads);
        Assert.Equal(0, provider.ProviderCalls);
    }

    /// <summary>
    /// Rejects a comment reference whose id the provider cannot read as an argument error, before credentials
    /// are read or the provider is reached.
    /// </summary>
    [Fact]
    public async Task Comments_RejectAnUnreadableCommentReferenceBeforeCredentials()
    {
        using ConnectorHarness provider = CreateHarness();
        CommentReferenceDto unreadable = provider.Comment with { CommentId = "not-a-number" };
        Func<Task>[] operations =
        [
            () => provider.Comments.ReplyAsync(provider.Origin, unreadable, "Reply", CancellationToken.None),
            () => provider.Comments.EditAsync(provider.Origin, unreadable, "Edit", CancellationToken.None),
            () => provider.Comments.DeleteAsync(provider.Origin, unreadable, CancellationToken.None)
        ];

        foreach (Func<Task> operation in operations)
        {
            await Assert.ThrowsAsync<ArgumentException>(operation);
        }

        Assert.Equal(0, provider.CredentialReads);
        Assert.Equal(0, provider.ProviderCalls);
    }

    /// <summary>
    /// Returns a task from every call and delivers the failure through it, also for input that is refused
    /// before anything else happens. A caller that collects tasks before awaiting them never sees a throw from
    /// the call itself.
    /// </summary>
    [Fact]
    public async Task Operations_DeliverEveryFailureThroughTheReturnedTask()
    {
        using ConnectorHarness provider = CreateHarness();
        PullRequestLocatorDto unusable = provider.Identity with { Reference = "external:42" };
        CommentReferenceDto unreadable = provider.Comment with { CommentId = "not-a-number" };
        Func<Task>[] operations =
        [
            () => provider.Queries.GetAsync(provider.Origin, unusable, CancellationToken.None),
            () => provider.Queries.GetDetailsAsync(provider.Origin, unusable, CancellationToken.None),
            () => provider.Comments.PostAsync(provider.Origin, provider.Identity, " ", null, CancellationToken.None),
            () => provider.Comments.PostAsync(provider.Origin, unusable, "Body", null, CancellationToken.None),
            () => provider.Comments.ReplyAsync(provider.Origin, unreadable, "Reply", CancellationToken.None),
            () => provider.Comments.EditAsync(provider.Origin, unreadable, "Edit", CancellationToken.None),
            () => provider.Comments.DeleteAsync(provider.Origin, unreadable, CancellationToken.None)
        ];

        foreach (Func<Task> operation in operations)
        {
            Task? pending = null;
            Exception? thrownByTheCall = Record.Exception(() => { pending = operation(); });

            Assert.Null(thrownByTheCall);
            Assert.NotNull(pending);
            await Assert.ThrowsAnyAsync<Exception>(() => pending);
        }
    }

    /// <summary>
    /// Honors a call that is already cancelled in all seven operations, before credentials are read or the
    /// provider is reached.
    /// </summary>
    [Fact]
    public async Task Operations_HonorACancelledCallBeforeCredentials()
    {
        using ConnectorHarness provider = CreateHarness();
        var cancelled = new CancellationToken(canceled: true);
        provider.Expect(cancelled);
        Func<Task>[] operations =
        [
            () => provider.Queries.ListActiveAsync(provider.Origin, cancelled),
            () => provider.Queries.GetAsync(provider.Origin, provider.Identity, cancelled),
            () => provider.Queries.GetDetailsAsync(provider.Origin, provider.Identity, cancelled),
            () => provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, cancelled),
            () => provider.Comments.ReplyAsync(provider.Origin, provider.Comment, "Reply", cancelled),
            () => provider.Comments.EditAsync(provider.Origin, provider.Comment, "Edit", cancelled),
            () => provider.Comments.DeleteAsync(provider.Origin, provider.Comment, cancelled)
        ];

        foreach (Func<Task> operation in operations)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(operation);
        }

        Assert.Equal(0, provider.CredentialReads);
        Assert.Equal(0, provider.ProviderCalls);
    }

    /// <summary>
    /// Surfaces the caller's own token when the caller cancels during a provider read, with no write
    /// dispatched.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Operations_SurfaceTheCallersTokenWhenCancelledDuringAProviderRead(bool write)
    {
        using ConnectorHarness provider = CreateHarness();
        using var cancellation = new CancellationTokenSource();
        provider.Expect(cancellation.Token);
        provider.CancelDuringRead(cancellation);

        OperationCanceledException failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write
            ? provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, cancellation.Token)
            : provider.Queries.GetAsync(provider.Origin, provider.Identity, cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(0, provider.Writes);
    }

    /// <summary>
    /// Reports missing credentials as their own kind, without reaching the provider.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Operations_ReportMissingCredentialsWithoutReachingTheProvider(bool write)
    {
        using ConnectorHarness provider = CreateHarness();
        provider.RemoveCredentials();

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() => write
            ? provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None)
            : provider.Queries.ListActiveAsync(provider.Origin, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.MissingCredentials, failure.Kind);
        Assert.False(failure.WriteMayHaveCompleted);
        Assert.Equal(0, provider.ProviderCalls);
    }

    /// <summary>
    /// Reports an identity mismatch when the provider answers with a pull request of another repository, and
    /// writes nothing to it.
    /// </summary>
    [Theory]
    [InlineData("get")]
    [InlineData("details")]
    [InlineData("post")]
    public async Task Operations_RejectAPullRequestOfAnotherRepositoryAsIdentityMismatch(string operation)
    {
        using ConnectorHarness provider = CreateHarness();
        provider.AnswerWithAnotherRepository();

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() => operation switch
        {
            "get" => provider.Queries.GetAsync(provider.Origin, provider.Identity, CancellationToken.None),
            "details" => provider.Queries.GetDetailsAsync(provider.Origin, provider.Identity, CancellationToken.None),
            _ => provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None)
        });

        Assert.Equal(PullRequestFailureKind.IdentityMismatch, failure.Kind);
        Assert.False(failure.WriteMayHaveCompleted);
        Assert.Equal(0, provider.Writes);
    }

    /// <summary>
    /// Maps a refused read to the recovery kind of its status code, and keeps the provider's text out of the
    /// message.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, PullRequestFailureKind.Authentication)]
    [InlineData(HttpStatusCode.Forbidden, PullRequestFailureKind.Permission)]
    [InlineData(HttpStatusCode.TooManyRequests, PullRequestFailureKind.RateLimit)]
    [InlineData(HttpStatusCode.BadRequest, PullRequestFailureKind.Validation)]
    [InlineData(HttpStatusCode.UnprocessableEntity, PullRequestFailureKind.Validation)]
    [InlineData(HttpStatusCode.NotFound, PullRequestFailureKind.Unavailable)]
    public async Task Reads_MapARefusalToItsRecoveryKindWithoutProviderText(HttpStatusCode status, PullRequestFailureKind expected)
    {
        using ConnectorHarness provider = CreateHarness();
        provider.RefuseReads(status);

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            provider.Queries.GetAsync(provider.Origin, provider.Identity, CancellationToken.None));

        Assert.Equal(expected, failure.Kind);
        Assert.False(failure.WriteMayHaveCompleted);
        AssertNoProviderText(failure);
    }

    /// <summary>
    /// Dispatches a refused write exactly once, maps it to the recovery kind of its status code and keeps the
    /// provider's text out of the message. A refusal says that the write was not applied; a server error leaves
    /// that open.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, PullRequestFailureKind.Authentication)]
    [InlineData(HttpStatusCode.Forbidden, PullRequestFailureKind.Permission)]
    [InlineData(HttpStatusCode.TooManyRequests, PullRequestFailureKind.RateLimit)]
    [InlineData(HttpStatusCode.UnprocessableEntity, PullRequestFailureKind.Validation)]
    [InlineData(HttpStatusCode.ServiceUnavailable, PullRequestFailureKind.Unavailable)]
    public async Task Writes_AreDispatchedOnceAndMapARefusalToItsRecoveryKind(HttpStatusCode status, PullRequestFailureKind expected)
    {
        using ConnectorHarness provider = CreateHarness();
        provider.RefuseWrites(status);

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None));

        Assert.Equal(expected, failure.Kind);
        Assert.Equal((int)status >= 500, failure.WriteMayHaveCompleted);
        AssertNoProviderText(failure);
        Assert.Equal(1, provider.Writes);
    }

    /// <summary>
    /// Says that a write may have completed when its outcome is unknown: after a lost answer and after a
    /// server error. It says so in the message and as a fact the caller can read. The write is not sent a
    /// second time.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Writes_SayThatAnUnknownOutcomeMayHideACompletedWrite(bool lostAnswer)
    {
        using ConnectorHarness provider = CreateHarness();
        if (lostAnswer)
        {
            provider.LoseAnswersToWrites();
        }
        else
        {
            provider.RefuseWrites(HttpStatusCode.ServiceUnavailable);
        }

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.Unavailable, failure.Kind);
        Assert.True(failure.WriteMayHaveCompleted);
        Assert.Contains("may have completed", failure.Message, StringComparison.Ordinal);
        AssertNoProviderText(failure);
        Assert.Equal(1, provider.Writes);
    }

    /// <summary>
    /// Reports a write whose receipt cannot be used as an invalid response that may hide a completed write, and
    /// does not send it a second time.
    /// </summary>
    [Fact]
    public async Task Writes_ReportAnUnusableReceiptAsAWriteThatMayHaveCompleted()
    {
        using ConnectorHarness provider = CreateHarness();
        provider.AnswerWritesWithAnUnusableReceipt();

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.InvalidResponse, failure.Kind);
        Assert.True(failure.WriteMayHaveCompleted);
        Assert.Equal(1, provider.Writes);
    }

    /// <summary>
    /// Leaves no doubt about a write that was never sent: the provider refuses the read of the pull request
    /// that comes before the write, or fails while handling it.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Writes_LeaveNoDoubtWhenThePullRequestCannotBeReadFirst(HttpStatusCode status)
    {
        using ConnectorHarness provider = CreateHarness();
        provider.RefuseReads(status);

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.Unavailable, failure.Kind);
        Assert.False(failure.WriteMayHaveCompleted);
        Assert.DoesNotContain("may have completed", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, provider.Writes);
    }

    /// <summary>
    /// Does not claim that a write may have completed when the provider answers that its target does not exist.
    /// </summary>
    [Fact]
    public async Task Writes_DoNotClaimCompletionWhenTheProviderAnswersNotFound()
    {
        using ConnectorHarness provider = CreateHarness();
        provider.RefuseWrites(HttpStatusCode.NotFound);

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.Unavailable, failure.Kind);
        Assert.False(failure.WriteMayHaveCompleted);
        Assert.DoesNotContain("may have completed", failure.Message, StringComparison.Ordinal);
        AssertNoProviderText(failure);
        Assert.Equal(1, provider.Writes);
    }

    /// <summary>
    /// A failure carries nothing of the provider: not in its message, not as its cause, and so not in the text
    /// that a log or an error report prints for it.
    /// </summary>
    private static void AssertNoProviderText(PullRequestAccessException failure)
    {
        Assert.DoesNotContain(ConnectorHarness.ProviderText, failure.Message, StringComparison.Ordinal);
        Assert.Null(failure.InnerException);
        Assert.DoesNotContain(ConnectorHarness.ProviderText, failure.ToString(), StringComparison.Ordinal);
    }
}
