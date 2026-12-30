using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Pins what each factory of <see cref="WorkspaceProviderException"/> states, because a host decides by the
/// failure, the reason and the wait and never by the message.
/// </summary>
public sealed class WorkspaceProviderExceptionTests
{
    private const string Message = "The text a caller may see.";
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(90);
    private static readonly InvalidOperationException s_cause = new("cause");

    /// <summary>
    /// Lists every factory with the failure, the reason, the wait and the cause it states.
    /// </summary>
    public static IEnumerable<Func<(Func<WorkspaceProviderException> Create, WorkspaceProviderFailure Failure, WorkspaceProviderUnavailableReason Reason,
        TimeSpan? RetryAfter, Exception? Cause)>> Factories()
    {
        yield return () => (() => WorkspaceProviderException.Invalid(Message),
            WorkspaceProviderFailure.InvalidRequest, WorkspaceProviderUnavailableReason.Unspecified, null, null);
        yield return () => (() => WorkspaceProviderException.NotFound(Message),
            WorkspaceProviderFailure.NotFound, WorkspaceProviderUnavailableReason.Unspecified, null, null);
        yield return () => (() => WorkspaceProviderException.InvalidMetadata(Message, s_cause),
            WorkspaceProviderFailure.InvalidMetadata, WorkspaceProviderUnavailableReason.Unspecified, null, s_cause);
        yield return () => (() => WorkspaceProviderException.Unavailable(Message, s_cause),
            WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.Unspecified, null, s_cause);
        yield return () => (() => WorkspaceProviderException.RateLimited(Message, s_wait),
            WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.RateLimited, s_wait, null);
        yield return () => (() => WorkspaceProviderException.RateLimited(Message, null),
            WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.RateLimited, null, null);
        yield return () => (() => WorkspaceProviderException.CredentialRefused(Message),
            WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.CredentialRefused, null, null);
        yield return () => (() => WorkspaceProviderException.PermissionDenied(Message),
            WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.PermissionDenied, null, null);
        yield return () => (() => WorkspaceProviderException.Outage(Message, s_wait, s_cause),
            WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.Outage, s_wait, s_cause);
        yield return () => (() => WorkspaceProviderException.Outage(Message),
            WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.Outage, null, null);
        yield return () => (() => WorkspaceProviderException.ResponseTooLarge(Message),
            WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.ResponseTooLarge, null, null);
        yield return () => (() => WorkspaceProviderException.RepositoryDisabled(Message),
            WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.RepositoryDisabled, null, null);
    }

    /// <summary>
    /// States the failure, the reason, the wait, the message and the cause of each factory.
    /// </summary>
    [Test]
    [MethodDataSource(nameof(Factories))]
    public async Task Factory_StatesItsFailureReasonWaitAndCause(Func<WorkspaceProviderException> create, WorkspaceProviderFailure failure,
        WorkspaceProviderUnavailableReason reason, TimeSpan? retryAfter, Exception? cause)
    {
        // Act
        WorkspaceProviderException actual = create();

        // Assert
        await Assert.That(actual.Failure).IsEqualTo(failure);
        await Assert.That(actual.Reason).IsEqualTo(reason);
        await Assert.That(actual.RetryAfter).IsEqualTo(retryAfter);
        await Assert.That(actual.Message).IsEqualTo(Message);
        await Assert.That(actual.InnerException).IsSameReferenceAs(cause);
    }

    /// <summary>
    /// Counts a wait below zero as a wait of zero, for both factories that take one, and keeps a wait of zero
    /// or more as it was stated.
    /// </summary>
    [Test]
    [Arguments(-1, 0)]
    [Arguments(0, 0)]
    [Arguments(1, 1)]
    public async Task Wait_BelowZero_CountsAsZero(int statedTicks, int expectedTicks)
    {
        // Arrange
        var stated = TimeSpan.FromTicks(statedTicks);

        // Act
        TimeSpan?[] actual =
        [
            WorkspaceProviderException.RateLimited(Message, stated).RetryAfter,
            WorkspaceProviderException.Outage(Message, stated).RetryAfter
        ];

        // Assert
        await Assert.That(actual).IsEquivalentTo(new TimeSpan?[] { TimeSpan.FromTicks(expectedTicks), TimeSpan.FromTicks(expectedTicks) },
            CollectionOrdering.Matching);
    }

    /// <summary>
    /// Keeps the unspecified reason the default value, so a failure that states none never claims a cause.
    /// </summary>
    [Test]
    public async Task Reason_Default_IsUnspecified()
    {
        // Act
        var actual = default(WorkspaceProviderUnavailableReason);

        // Assert
        await Assert.That(actual).IsEqualTo(WorkspaceProviderUnavailableReason.Unspecified);
    }
}
