using System.Net;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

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
    internal abstract ConnectorHarness Sut { get; }

    /// <summary>
    /// Returns the identity that was asked for from the list, the preview and the detail.
    /// </summary>
    [Test]
    public async Task Queries_ReturnTheIdentityTheyWereAskedFor()
    {
        // Arrange
        using ConnectorHarness provider = Sut;

        // Act
        IReadOnlyList<PullRequestPreviewDto> actual = await provider.Queries.ListActiveAsync(provider.Origin, CancellationToken.None);

        // Assert
        PullRequestPreviewDto listed = await Assert.That(actual).HasSingleItem();
        PullRequestPreviewDto selected = await provider.Queries.GetAsync(provider.Origin, provider.Identity, CancellationToken.None);
        (PullRequestSnapshotDto observation, _) = await provider.Queries.GetDetailsAsync(provider.Origin, provider.Identity, CancellationToken.None);

        await Assert.That(listed.Observation.Identity).IsEqualTo(provider.Identity);
        await Assert.That(selected.Observation.Identity).IsEqualTo(provider.Identity);
        await Assert.That(observation.Identity).IsEqualTo(provider.Identity);
    }

    /// <summary>
    /// Posts a general comment with one write and returns a reference to it on the same pull request.
    /// </summary>
    [Test]
    public async Task Comments_PostAGeneralCommentAndReturnItsReference()
    {
        // Arrange
        using ConnectorHarness provider = Sut;

        // Act
        CommentReferenceDto posted = await provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None);

        // Assert
        await Assert.That(posted.PullRequest).IsEqualTo(provider.Identity);
        await Assert.That(posted.Kind).IsEqualTo(CommentKind.General);
        await Assert.That(string.IsNullOrWhiteSpace(posted.CommentId)).IsFalse();
        await Assert.That(provider.Writes).IsEqualTo(1);
    }

    /// <summary>
    /// Refuses an origin of another provider as invalid input, before credentials are read or the provider is
    /// reached.
    /// </summary>
    [Test]
    [Arguments(ProviderOperation.List)]
    [Arguments(ProviderOperation.Get)]
    [Arguments(ProviderOperation.Details)]
    [Arguments(ProviderOperation.Post)]
    public async Task Operations_RefuseAnOriginOfAnotherProviderBeforeCredentials(ProviderOperation operation)
    {
        using ConnectorHarness provider = Sut;
        Func<Task> act = () => Invoke(provider, operation, origin: provider.ForeignOrigin);

        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Validation);
        await AssertNoTrafficAsync(provider);
    }

    /// <summary>
    /// Refuses a missing, non-positive, overflowing or non-numeric reference before credentials or provider calls.
    /// </summary>
    [Test]
    [Arguments(ProviderOperation.Get, null)]
    [Arguments(ProviderOperation.Get, "number:0")]
    [Arguments(ProviderOperation.Get, "number:2147483648")]
    [Arguments(ProviderOperation.Get, "external:42")]
    [Arguments(ProviderOperation.Details, null)]
    [Arguments(ProviderOperation.Details, "number:0")]
    [Arguments(ProviderOperation.Details, "number:2147483648")]
    [Arguments(ProviderOperation.Details, "external:42")]
    [Arguments(ProviderOperation.Post, null)]
    [Arguments(ProviderOperation.Post, "number:0")]
    [Arguments(ProviderOperation.Post, "number:2147483648")]
    [Arguments(ProviderOperation.Post, "external:42")]
    public async Task Operations_RefuseAnUnusableReferenceBeforeCredentials(ProviderOperation operation, string? reference)
    {
        using ConnectorHarness provider = Sut;
        PullRequestLocatorDto identity = provider.Identity with { Reference = reference! };
        Func<Task> act = () => Invoke(provider, operation, identity: identity);

        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Validation);
        await AssertNoTrafficAsync(provider);
    }

    /// <summary>
    /// Reports an organization mismatch before credentials or provider calls.
    /// </summary>
    [Test]
    [Arguments(ProviderOperation.Get)]
    [Arguments(ProviderOperation.Details)]
    [Arguments(ProviderOperation.Post)]
    public async Task Operations_RejectAnIdentityOfAnotherOrganizationBeforeCredentials(ProviderOperation operation)
    {
        using ConnectorHarness provider = Sut;
        Func<Task> act = () => Invoke(provider, operation, identity: provider.IdentityOfAnotherOrganization);

        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.IdentityMismatch);
        await AssertNoTrafficAsync(provider);
    }

    /// <summary>
    /// Rejects empty comment text before credentials or provider calls.
    /// </summary>
    [Test]
    [Arguments(ProviderOperation.Post, "")]
    [Arguments(ProviderOperation.Post, "   ")]
    [Arguments(ProviderOperation.Reply, "")]
    [Arguments(ProviderOperation.Reply, "   ")]
    [Arguments(ProviderOperation.Edit, "")]
    [Arguments(ProviderOperation.Edit, "   ")]
    public async Task Comments_RejectEmptyTextBeforeCredentials(ProviderOperation operation, string content)
    {
        using ConnectorHarness provider = Sut;
        await Assert.That(() => Invoke(provider, operation, body: content)).ThrowsExactly<ArgumentException>();
        await AssertNoTrafficAsync(provider);
    }

    /// <summary>
    /// Rejects an unreadable comment ID before credentials or provider calls.
    /// </summary>
    [Test]
    [Arguments(ProviderOperation.Reply)]
    [Arguments(ProviderOperation.Edit)]
    [Arguments(ProviderOperation.Delete)]
    public async Task Comments_RejectAnUnreadableCommentReferenceBeforeCredentials(ProviderOperation operation)
    {
        using ConnectorHarness provider = Sut;
        CommentReferenceDto unreadable = provider.Comment with { CommentId = "not-a-number" };

        await Assert.That(() => Invoke(provider, operation, comment: unreadable)).ThrowsExactly<ArgumentException>();
        await AssertNoTrafficAsync(provider);
    }

    /// <summary>
    /// Returns a faulted task even when validation fails before the first provider call.
    /// </summary>
    [Test]
    [Arguments(ProviderOperation.Get, "Body", true)]
    [Arguments(ProviderOperation.Details, "Body", true)]
    [Arguments(ProviderOperation.Post, " ", false)]
    [Arguments(ProviderOperation.Post, "Body", true)]
    [Arguments(ProviderOperation.Reply, "Reply", false)]
    [Arguments(ProviderOperation.Edit, "Edit", false)]
    [Arguments(ProviderOperation.Delete, "Body", false)]
    public async Task Operations_DeliverEveryFailureThroughTheReturnedTask(ProviderOperation operation, string body, bool invalidIdentity)
    {
        using ConnectorHarness provider = Sut;
        PullRequestLocatorDto? identity = invalidIdentity ? provider.Identity with { Reference = "external:42" } : null;
        CommentReferenceDto unreadable = provider.Comment with { CommentId = "not-a-number" };

        Task pending = Invoke(provider, operation, identity: identity, comment: unreadable, body: body);

        if (invalidIdentity)
        {
            await Assert.That(() => pending).ThrowsExactly<PullRequestAccessException>();
        }
        else
        {
            await Assert.That(() => pending).ThrowsExactly<ArgumentException>();
        }
    }

    /// <summary>
    /// Honors pre-cancellation before credentials or provider calls.
    /// </summary>
    [Test]
    [Arguments(ProviderOperation.List)]
    [Arguments(ProviderOperation.Get)]
    [Arguments(ProviderOperation.Details)]
    [Arguments(ProviderOperation.Post)]
    [Arguments(ProviderOperation.Reply)]
    [Arguments(ProviderOperation.Edit)]
    [Arguments(ProviderOperation.Delete)]
    public async Task Operations_HonorACancelledCallBeforeCredentials(ProviderOperation operation)
    {
        using ConnectorHarness provider = Sut;
        var cancelled = new CancellationToken(canceled: true);
        provider.Expect(cancelled);

        await Assert.That(() => Invoke(provider, operation, cancellationToken: cancelled)).Throws<OperationCanceledException>();
        await AssertNoTrafficAsync(provider);
    }

    /// <summary>
    /// Names the public operation so a failing contract case identifies its entry point.
    /// </summary>
    public enum ProviderOperation
    {
        List,
        Get,
        Details,
        Post,
        Reply,
        Edit,
        Delete
    }

    private static Task Invoke(ConnectorHarness provider, ProviderOperation operation, string? origin = null,
        PullRequestLocatorDto? identity = null, CommentReferenceDto? comment = null, string body = "Body", CancellationToken cancellationToken = default)
    {
        origin ??= provider.Origin;
        return operation switch
        {
            ProviderOperation.List => provider.Queries.ListActiveAsync(origin, cancellationToken),
            ProviderOperation.Get => provider.Queries.GetAsync(origin, identity ?? provider.Identity, cancellationToken),
            ProviderOperation.Details => provider.Queries.GetDetailsAsync(origin, identity ?? provider.Identity, cancellationToken),
            ProviderOperation.Post => provider.Comments.PostAsync(origin, identity ?? provider.Identity, body, null, cancellationToken),
            ProviderOperation.Reply => provider.Comments.ReplyAsync(origin, comment ?? provider.Comment, body, cancellationToken),
            ProviderOperation.Edit => provider.Comments.EditAsync(origin, comment ?? provider.Comment, body, cancellationToken),
            ProviderOperation.Delete => provider.Comments.DeleteAsync(origin, comment ?? provider.Comment, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
    }

    private static async Task AssertNoTrafficAsync(ConnectorHarness provider)
    {
        await Assert.That(provider.CredentialReads).IsEqualTo(0);
        await Assert.That(provider.ProviderCalls).IsEqualTo(0);
    }

    /// <summary>
    /// Surfaces the caller's own token when the caller cancels during a provider read, with no write
    /// dispatched.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Operations_SurfaceTheCallersTokenWhenCancelledDuringAProviderRead(bool write)
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        using var cancellation = new CancellationTokenSource();
        provider.Expect(cancellation.Token);
        provider.CancelDuringRead(cancellation);

        // Act
        Func<Task> act = () => write
            ? provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, cancellation.Token)
            : provider.Queries.GetAsync(provider.Origin, provider.Identity, cancellation.Token);

        // Assert
        OperationCanceledException failure = (await Assert.That(act).Throws<OperationCanceledException>())!;

        await Assert.That(failure.CancellationToken).IsEqualTo(cancellation.Token);
        await Assert.That(provider.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// Reports missing credentials as their own kind, without reaching the provider.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Operations_ReportMissingCredentialsWithoutReachingTheProvider(bool write)
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        provider.RemoveCredentials();

        // Act
        Func<Task> act = () => write
            ? provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None)
            : provider.Queries.ListActiveAsync(provider.Origin, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.MissingCredentials);
        await Assert.That(failure.WriteMayHaveCompleted).IsFalse();
        await Assert.That(provider.ProviderCalls).IsEqualTo(0);
    }

    /// <summary>
    /// Reports an identity mismatch when the provider answers with a pull request of another repository, and
    /// writes nothing to it.
    /// </summary>
    [Test]
    [Arguments("get")]
    [Arguments("details")]
    [Arguments("post")]
    public async Task Operations_RejectAPullRequestOfAnotherRepositoryAsIdentityMismatch(string operation)
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        provider.AnswerWithAnotherRepository();

        // Act
        Func<Task> act = () => operation switch
        {
            "get" => provider.Queries.GetAsync(provider.Origin, provider.Identity, CancellationToken.None),
            "details" => provider.Queries.GetDetailsAsync(provider.Origin, provider.Identity, CancellationToken.None),
            _ => provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None)
        };

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.IdentityMismatch);
        await Assert.That(failure.WriteMayHaveCompleted).IsFalse();
        await Assert.That(provider.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// Maps a refused read to the recovery kind of its status code, and keeps the provider's text out of the
    /// message.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.Unauthorized, PullRequestFailureKind.Authentication)]
    [Arguments(HttpStatusCode.Forbidden, PullRequestFailureKind.Permission)]
    [Arguments(HttpStatusCode.TooManyRequests, PullRequestFailureKind.RateLimit)]
    [Arguments(HttpStatusCode.BadRequest, PullRequestFailureKind.Validation)]
    [Arguments(HttpStatusCode.UnprocessableEntity, PullRequestFailureKind.Validation)]
    [Arguments(HttpStatusCode.NotFound, PullRequestFailureKind.Unavailable)]
    public async Task Reads_MapARefusalToItsRecoveryKindWithoutProviderText(HttpStatusCode status, PullRequestFailureKind expected)
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        provider.RefuseReads(status);

        // Act
        Func<Task> act = () =>
            provider.Queries.GetAsync(provider.Origin, provider.Identity, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(expected);
        await Assert.That(failure.WriteMayHaveCompleted).IsFalse();
        await AssertNoProviderText(failure);
    }

    /// <summary>
    /// Dispatches a refused write exactly once, maps it to the recovery kind of its status code and keeps the
    /// provider's text out of the message. A refusal says that the write was not applied; a server error leaves
    /// that open.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.Unauthorized, PullRequestFailureKind.Authentication)]
    [Arguments(HttpStatusCode.Forbidden, PullRequestFailureKind.Permission)]
    [Arguments(HttpStatusCode.TooManyRequests, PullRequestFailureKind.RateLimit)]
    [Arguments(HttpStatusCode.UnprocessableEntity, PullRequestFailureKind.Validation)]
    [Arguments(HttpStatusCode.ServiceUnavailable, PullRequestFailureKind.Unavailable)]
    public async Task Writes_AreDispatchedOnceAndMapARefusalToItsRecoveryKind(HttpStatusCode status, PullRequestFailureKind expected)
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        provider.RefuseWrites(status);

        // Act
        Func<Task> act = () =>
            provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(expected);
        await Assert.That(failure.WriteMayHaveCompleted).IsEqualTo((int)status >= 500);
        await AssertNoProviderText(failure);
        await Assert.That(provider.Writes).IsEqualTo(1);
    }

    /// <summary>
    /// Says that a write may have completed when its outcome is unknown: after a lost answer and after a
    /// server error. It says so in the message and as a fact the caller can read. The write is not sent a
    /// second time.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Writes_SayThatAnUnknownOutcomeMayHideACompletedWrite(bool lostAnswer)
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        if (lostAnswer)
        {
            provider.LoseAnswersToWrites();
        }
        else
        {
            provider.RefuseWrites(HttpStatusCode.ServiceUnavailable);
        }

        // Act
        Func<Task> act = () =>
            provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(failure.WriteMayHaveCompleted).IsTrue();
        await Assert.That(failure.Message).Contains("may have completed", StringComparison.Ordinal);
        await AssertNoProviderText(failure);
        await Assert.That(provider.Writes).IsEqualTo(1);
    }

    /// <summary>
    /// Says that a write may have completed when the caller cancels after the write was sent, because a sent
    /// write is never recalled. The caller gets that failure and no cancellation, and the write is not sent a
    /// second time.
    /// </summary>
    [Test]
    [Arguments("Post")]
    [Arguments("Edit")]
    [Arguments("Delete")]
    public async Task Writes_SayThatACancellationAfterDispatchMayHideACompletedWrite(string operation)
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        using var cancellation = new CancellationTokenSource();
        provider.Expect(cancellation.Token);
        provider.CancelDuringWrite(cancellation);

        // Act
        Func<Task> act = () => operation switch
        {
            "Post" => provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, cancellation.Token),
            "Edit" => provider.Comments.EditAsync(provider.Origin, provider.Comment, "Edit", cancellation.Token),
            _ => provider.Comments.DeleteAsync(provider.Origin, provider.Comment, cancellation.Token)
        };

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(failure.WriteMayHaveCompleted).IsTrue();
        await Assert.That(failure.Message).Contains("may have completed", StringComparison.Ordinal);
        await Assert.That(cancellation.IsCancellationRequested).IsTrue();
        await Assert.That(provider.Writes).IsEqualTo(1);
    }

    /// <summary>
    /// Reports a write whose receipt cannot be used as an invalid response that may hide a completed write, and
    /// does not send it a second time.
    /// </summary>
    [Test]
    public async Task Writes_ReportAnUnusableReceiptAsAWriteThatMayHaveCompleted()
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        provider.AnswerWritesWithAnUnusableReceipt();

        // Act
        Func<Task> act = () =>
            provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(failure.WriteMayHaveCompleted).IsTrue();
        await Assert.That(provider.Writes).IsEqualTo(1);
    }

    /// <summary>
    /// Leaves no doubt about a write that was never sent: the provider refuses the read of the pull request
    /// that comes before the write, or fails while handling it.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.NotFound)]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    public async Task Writes_LeaveNoDoubtWhenThePullRequestCannotBeReadFirst(HttpStatusCode status)
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        provider.RefuseReads(status);

        // Act
        Func<Task> act = () =>
            provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(failure.WriteMayHaveCompleted).IsFalse();
        await Assert.That(failure.Message).DoesNotContain("may have completed", StringComparison.Ordinal);
        await Assert.That(provider.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// Does not claim that a write may have completed when the provider answers that its target does not exist.
    /// </summary>
    [Test]
    public async Task Writes_DoNotClaimCompletionWhenTheProviderAnswersNotFound()
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        provider.RefuseWrites(HttpStatusCode.NotFound);

        // Act
        Func<Task> act = () =>
            provider.Comments.PostAsync(provider.Origin, provider.Identity, "Body", null, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(failure.WriteMayHaveCompleted).IsFalse();
        await Assert.That(failure.Message).DoesNotContain("may have completed", StringComparison.Ordinal);
        await AssertNoProviderText(failure);
        await Assert.That(provider.Writes).IsEqualTo(1);
    }

    /// <summary>
    /// A failure carries nothing of the provider: not in its message, not as its cause, and so not in the text
    /// that a log or an error report prints for it.
    /// </summary>
    private static async Task AssertNoProviderText(PullRequestAccessException failure)
    {
        await Assert.That(failure.Message).DoesNotContain(ConnectorHarness.ProviderText, StringComparison.Ordinal);
        await Assert.That(failure.InnerException).IsNull();
        await Assert.That(failure.ToString()).DoesNotContain(ConnectorHarness.ProviderText, StringComparison.Ordinal);
    }
}
