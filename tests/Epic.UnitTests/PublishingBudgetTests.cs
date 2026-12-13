using System.Threading.RateLimiting;
using Epic.Mcp;
using Epic.Mcp.Host;

namespace Epic.UnitTests;

/// <summary>
/// Verifies the separate budget of the actions that write to an external provider.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "publishing-budget")]
public sealed class PublishingBudgetTests
{
    private const string Publish = "reviews.publish";

    /// <summary>
    /// A publishing action draws one permit from each budget; any other action leaves the publishing budget alone.
    /// </summary>
    /// <param name="action">The demanded action.</param>
    /// <param name="publishingPermits">The permits the publishing limiter must have been asked for.</param>
    [Test]
    [Arguments(Publish, 1)]
    [Arguments("reviews.register", 0)]
    [Arguments("index.read", 0)]
    public async Task Demand_Action_DrawsOnThePublishingBudgetOnlyWhenItPublishes(string action, int publishingPermits)
    {
        // Arrange
        var shared = new LimiterDouble(granted: true);
        var publishing = new LimiterDouble(granted: true);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization(null), shared, publishing);

        // Act
        subject.Demand(action);

        // Assert
        await Assert.That(shared.Requests).IsEqualTo(1);
        await Assert.That(publishing.Requests).IsEqualTo(publishingPermits);
    }

    /// <summary>
    /// A spent publishing budget refuses the call and says how long to wait, rounded up to whole seconds.
    /// </summary>
    /// <param name="milliseconds">The wait the limiter reports, or -1 when it reports none.</param>
    /// <param name="expected">The wait named in the refusal.</param>
    [Test]
    [Arguments(10_000, "Wait 10 seconds,")]
    [Arguments(1_000, "Wait 1 second,")]
    [Arguments(400, "Wait 1 second,")]
    [Arguments(2_300, "Wait 3 seconds,")]
    [Arguments(-1, "Wait 10 seconds,")]
    public async Task Demand_PublishingBudgetSpent_RefusesWithTheTimeToWait(int milliseconds, string expected)
    {
        // Arrange
        TimeSpan? retryAfter = milliseconds < 0 ? null : TimeSpan.FromMilliseconds(milliseconds);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization(null), new LimiterDouble(granted: true),
            new LimiterDouble(granted: false, retryAfter));

        // Act
        Action act = () => subject.Demand(Publish);

        // Assert
        PublishBudgetExceededException refusal = (await Assert.That(act).ThrowsExactly<PublishBudgetExceededException>())!;
        await Assert.That(refusal.RetryAfter).IsEqualTo(retryAfter ?? RateLimitedAuthorization.PublishReplenishment);
        await Assert.That(refusal.Message).IsEqualTo($"Publishing limit reached. Nothing was published. {expected} then repeat the call with the same arguments.");
    }

    /// <summary>
    /// A caller without the publishing permission is denied before either budget is touched.
    /// </summary>
    [Test]
    public async Task Demand_PublishingDenied_SpendsNoPermit()
    {
        // Arrange
        var shared = new LimiterDouble(granted: true);
        var publishing = new LimiterDouble(granted: true);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization("reviews.read"), shared, publishing);

        // Act
        Action act = () => subject.Demand(Publish);

        // Assert
        await Assert.That(act).ThrowsExactly<CapabilityDeniedException>();
        await Assert.That(shared.Requests).IsEqualTo(0);
        await Assert.That(publishing.Requests).IsEqualTo(0);
    }

    /// <summary>
    /// The production budget lets six publishing calls through, refuses the next one for ten seconds and keeps
    /// serving other actions.
    /// </summary>
    /// <remarks>
    /// <c>docs/security-configuration.md</c> promises both numbers, so the test states them itself. Read from the
    /// constants of production, they would follow a change of the budget.
    /// </remarks>
    [Test]
    public async Task Demand_ProductionBudget_AllowsSixPublishingCallsThenRefusesPublishingAlone()
    {
        // Arrange
        const int AllowedAtOnce = 6;
        var replenishment = TimeSpan.FromSeconds(10);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization(null));
        for (var call = 0; call < AllowedAtOnce; call++)
        {
            subject.Demand(Publish);
        }

        // Act
        Action publish = () => subject.Demand(Publish);
        Action read = () => subject.Demand("reviews.read");

        // Assert
        PublishBudgetExceededException refusal = (await Assert.That(publish).ThrowsExactly<PublishBudgetExceededException>())!;
        await Assert.That(refusal.RetryAfter).IsEqualTo(replenishment);
        await Assert.That(read).ThrowsNothing();
    }

    private sealed class LimiterDouble(bool granted, TimeSpan? retryAfter = null) : RateLimiter
    {
        internal int Requests { get; private set; }
        public override TimeSpan? IdleDuration => null;
        public override RateLimiterStatistics? GetStatistics() => null;
        protected override RateLimitLease AttemptAcquireCore(int permitCount)
        {
            Requests += permitCount;
            return new LeaseDouble(granted, retryAfter);
        }

        protected override ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Synchronous permission checks must not queue.");
    }

    private sealed class LeaseDouble(bool granted, TimeSpan? retryAfter) : RateLimitLease
    {
        public override bool IsAcquired => granted;
        public override IEnumerable<string> MetadataNames => retryAfter is null ? [] : [MetadataName.RetryAfter.Name];
        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = metadataName == MetadataName.RetryAfter.Name ? retryAfter : null;
            return metadata is not null;
        }
    }
}
