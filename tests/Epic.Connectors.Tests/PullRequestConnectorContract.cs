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
    public async Task Operations_RefuseAnOriginOfAnotherProviderBeforeCredentials()
    {
        // Arrange
        using ConnectorHarness provider = Sut;

        // Act
        Func<Task>[] operations =
        [
            () => provider.Queries.ListActiveAsync(provider.ForeignOrigin, CancellationToken.None),
            () => provider.Queries.GetAsync(provider.ForeignOrigin, provider.Identity, CancellationToken.None),
            () => provider.Queries.GetDetailsAsync(provider.ForeignOrigin, provider.Identity, CancellationToken.None),
            () => provider.Comments.PostAsync(provider.ForeignOrigin, provider.Identity, "Body", null, CancellationToken.None)
        ];

        // Assert
        foreach (Func<Task> operation in operations)
        {
            PullRequestAccessException failure = (await Assert.That(operation).ThrowsExactly<PullRequestAccessException>())!;
            await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Validation);
        }

        await Assert.That(provider.CredentialReads).IsEqualTo(0);
        await Assert.That(provider.ProviderCalls).IsEqualTo(0);
    }

    /// <summary>
    /// Refuses a missing, non-positive, overflowing or non-numeric reference as invalid input, before
    /// credentials are read or the provider is reached.
    /// </summary>
    [Test]
    [Arguments(null)]
    [Arguments("number:0")]
    [Arguments("number:2147483648")]
    [Arguments("external:42")]
    public async Task Operations_RefuseAnUnusableReferenceBeforeCredentials(string? reference)
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        PullRequestLocatorDto identity = provider.Identity with { Reference = reference! };

        // Act
        Func<Task>[] operations =
        [
            () => provider.Queries.GetAsync(provider.Origin, identity, CancellationToken.None),
            () => provider.Queries.GetDetailsAsync(provider.Origin, identity, CancellationToken.None),
            () => provider.Comments.PostAsync(provider.Origin, identity, "Body", null, CancellationToken.None)
        ];

        // Assert
        foreach (Func<Task> operation in operations)
        {
            PullRequestAccessException failure = (await Assert.That(operation).ThrowsExactly<PullRequestAccessException>())!;
            await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Validation);
        }

        await Assert.That(provider.CredentialReads).IsEqualTo(0);
        await Assert.That(provider.ProviderCalls).IsEqualTo(0);
    }

    /// <summary>
    /// Reports an identity mismatch for a well-formed identity of another organization than the origin, before
    /// credentials are read or the provider is reached.
    /// </summary>
    [Test]
    public async Task Operations_RejectAnIdentityOfAnotherOrganizationBeforeCredentials()
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        PullRequestLocatorDto identity = provider.IdentityOfAnotherOrganization;

        // Act
        Func<Task>[] operations =
        [
            () => provider.Queries.GetAsync(provider.Origin, identity, CancellationToken.None),
            () => provider.Queries.GetDetailsAsync(provider.Origin, identity, CancellationToken.None),
            () => provider.Comments.PostAsync(provider.Origin, identity, "Body", null, CancellationToken.None)
        ];

        // Assert
        foreach (Func<Task> operation in operations)
        {
            PullRequestAccessException failure = (await Assert.That(operation).ThrowsExactly<PullRequestAccessException>())!;
            await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.IdentityMismatch);
        }

        await Assert.That(provider.CredentialReads).IsEqualTo(0);
        await Assert.That(provider.ProviderCalls).IsEqualTo(0);
    }

    /// <summary>
    /// Rejects empty comment text as an argument error in every operation that takes text, before credentials
    /// are read or the provider is reached.
    /// </summary>
    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task Comments_RejectEmptyTextBeforeCredentials(string content)
    {
        // Arrange
        using ConnectorHarness provider = Sut;

        // Act
        Func<Task>[] operations =
        [
            () => provider.Comments.PostAsync(provider.Origin, provider.Identity, content, null, CancellationToken.None),
            () => provider.Comments.ReplyAsync(provider.Origin, provider.Comment, content, CancellationToken.None),
            () => provider.Comments.EditAsync(provider.Origin, provider.Comment, content, CancellationToken.None)
        ];

        // Assert
        foreach (Func<Task> operation in operations)
        {
            await Assert.That(operation).ThrowsExactly<ArgumentException>();
        }

        await Assert.That(provider.CredentialReads).IsEqualTo(0);
        await Assert.That(provider.ProviderCalls).IsEqualTo(0);
    }

    /// <summary>
    /// Rejects a comment reference whose id the provider cannot read as an argument error, before credentials
    /// are read or the provider is reached.
    /// </summary>
    [Test]
    public async Task Comments_RejectAnUnreadableCommentReferenceBeforeCredentials()
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        CommentReferenceDto unreadable = provider.Comment with { CommentId = "not-a-number" };

        // Act
        Func<Task>[] operations =
        [
            () => provider.Comments.ReplyAsync(provider.Origin, unreadable, "Reply", CancellationToken.None),
            () => provider.Comments.EditAsync(provider.Origin, unreadable, "Edit", CancellationToken.None),
            () => provider.Comments.DeleteAsync(provider.Origin, unreadable, CancellationToken.None)
        ];

        // Assert
        foreach (Func<Task> operation in operations)
        {
            await Assert.That(operation).ThrowsExactly<ArgumentException>();
        }

        await Assert.That(provider.CredentialReads).IsEqualTo(0);
        await Assert.That(provider.ProviderCalls).IsEqualTo(0);
    }

    /// <summary>
    /// Returns a task from every call and delivers the failure through it, also for input that is refused
    /// before anything else happens. A caller that collects tasks before awaiting them never sees a throw from
    /// the call itself.
    /// </summary>
    [Test]
    public async Task Operations_DeliverEveryFailureThroughTheReturnedTask()
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        PullRequestLocatorDto unusable = provider.Identity with { Reference = "external:42" };
        CommentReferenceDto unreadable = provider.Comment with { CommentId = "not-a-number" };

        // Act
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

        // Assert
        foreach (Func<Task> operation in operations)
        {
            Task pending = operation();
            await Assert.That(() => pending).Throws<Exception>();
        }
    }

    /// <summary>
    /// Honors a call that is already cancelled in all seven operations, before credentials are read or the
    /// provider is reached.
    /// </summary>
    [Test]
    public async Task Operations_HonorACancelledCallBeforeCredentials()
    {
        // Arrange
        using ConnectorHarness provider = Sut;
        var cancelled = new CancellationToken(canceled: true);
        provider.Expect(cancelled);

        // Act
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

        // Assert
        foreach (Func<Task> operation in operations)
        {
            await Assert.That(operation).Throws<OperationCanceledException>();
        }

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
