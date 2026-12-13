using System.Threading.RateLimiting;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Requests;
using Epic.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Verifies the separate budget of the actions that store data where other people read it.
/// </summary>
[Property("Boundary", "Unit")]
[EpicRequirement("REQ-C22")]
public sealed class SharingBudgetTests
{
    private const string Share = "index.share";

    /// <summary>
    /// A sharing action draws one permit from the shared budget and one from the sharing budget. Any other action
    /// leaves the sharing budget alone, and a sharing action leaves the publishing budget alone.
    /// </summary>
    /// <param name="action">The demanded action.</param>
    /// <param name="sharingPermits">The permits the sharing limiter must have been asked for.</param>
    /// <param name="publishingPermits">The permits the publishing limiter must have been asked for.</param>
    [Test]
    [Arguments(Share, 1, 0)]
    [Arguments("index.write", 0, 0)]
    [Arguments("index.read", 0, 0)]
    [Arguments("reviews.publish", 0, 1)]
    public async Task Demand_Action_DrawsOnTheSharingBudgetOnlyWhenItShares(string action, int sharingPermits, int publishingPermits)
    {
        // Arrange
        var shared = new LimiterDouble(granted: true);
        var publishing = new LimiterDouble(granted: true);
        var sharing = new LimiterDouble(granted: true);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization(null), shared, publishing, sharing);

        // Act
        subject.Demand(action);

        // Assert
        await Assert.That((shared.Requests, sharing.Requests, publishing.Requests)).IsEqualTo((1, sharingPermits, publishingPermits));
    }

    /// <summary>
    /// A typed request draws in two places. Its permission step takes one permit from the shared budget and leaves
    /// the budget of the effect alone. The write of a request that is new draws the budget of the effect, and only
    /// for an action that has one.
    /// </summary>
    /// <param name="action">The action of the request type.</param>
    /// <param name="sharingPermits">The permits the sharing limiter must have been asked for by the write.</param>
    /// <param name="publishingPermits">The permits the publishing limiter must have been asked for by the write.</param>
    [Test]
    [Arguments(Share, 1, 0)]
    [Arguments("index.write", 0, 0)]
    [Arguments("reviews.publish", 0, 1)]
    public async Task TypedRequest_Action_TakesItsPermitAtThePermissionStepAndTheEffectBudgetInTheWrite(string action, int sharingPermits,
        int publishingPermits)
    {
        // Arrange
        var shared = new LimiterDouble(granted: true);
        var publishing = new LimiterDouble(granted: true);
        var sharing = new LimiterDouble(granted: true);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization(null), shared, publishing, sharing);
        var context = new CapabilityContext("index.add_document", InstallationKind.Connected, RequestDoor.ModelTool);

        // Act
        bool allowed = subject.Allows(action, "epic://index/target", context);
        subject.Demand(action, "epic://index/target", context);
        (int Shared, int Sharing, int Publishing) afterThePermission = (shared.Requests, sharing.Requests, publishing.Requests);
        subject.Charge(action, "epic://index/target", context);

        // Assert
        await Assert.That(allowed).IsTrue();
        await Assert.That(afterThePermission).IsEqualTo((1, 0, 0));
        await Assert.That((shared.Requests, sharing.Requests, publishing.Requests)).IsEqualTo((1, sharingPermits, publishingPermits));
    }

    /// <summary>
    /// A spent budget of the effect refuses the write of a typed request with the same refusal as a call of a tool.
    /// </summary>
    [Test]
    public async Task TypedRequest_SharingBudgetSpent_RefusesInTheWrite()
    {
        // Arrange
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization(null), new LimiterDouble(granted: true),
            new LimiterDouble(granted: true), new LimiterDouble(granted: false, TimeSpan.FromSeconds(3)));
        var context = new CapabilityContext("index.add_document", InstallationKind.Connected, RequestDoor.ModelTool);
        subject.Demand(Share, "epic://index/target", context);

        // Act
        Action act = () => subject.Charge(Share, "epic://index/target", context);

        // Assert
        ShareBudgetExceededException refusal = (await Assert.That(act).ThrowsExactly<ShareBudgetExceededException>())!;
        await Assert.That(refusal is IBudgetRefusal).IsTrue();
    }

    /// <summary>
    /// A spent sharing budget refuses the call and says how long to wait, rounded up to whole seconds.
    /// </summary>
    /// <param name="milliseconds">The wait the limiter reports, or -1 when it reports none.</param>
    /// <param name="expected">The wait named in the refusal.</param>
    [Test]
    [Arguments(3_000, "Wait 3 seconds,")]
    [Arguments(1_000, "Wait 1 second,")]
    [Arguments(400, "Wait 1 second,")]
    [Arguments(2_300, "Wait 3 seconds,")]
    [Arguments(-1, "Wait 3 seconds,")]
    public async Task Demand_SharingBudgetSpent_RefusesWithTheTimeToWait(int milliseconds, string expected)
    {
        // Arrange
        TimeSpan? retryAfter = milliseconds < 0 ? null : TimeSpan.FromMilliseconds(milliseconds);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization(null), new LimiterDouble(granted: true),
            new LimiterDouble(granted: true), new LimiterDouble(granted: false, retryAfter));

        // Act
        Action act = () => subject.Demand(Share);

        // Assert
        ShareBudgetExceededException refusal = (await Assert.That(act).ThrowsExactly<ShareBudgetExceededException>())!;
        await Assert.That(refusal.RetryAfter).IsEqualTo(retryAfter ?? RateLimitedAuthorization.ShareReplenishment);
        await Assert.That(refusal.Message).IsEqualTo($"Sharing limit reached. Nothing was stored. {expected} then repeat the call with the same arguments.");
    }

    /// <summary>
    /// A caller without the sharing permission is denied before any budget is touched.
    /// </summary>
    [Test]
    public async Task Demand_SharingDenied_SpendsNoPermit()
    {
        // Arrange
        var shared = new LimiterDouble(granted: true);
        var sharing = new LimiterDouble(granted: true);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization("index.read,index.write"), shared,
            new LimiterDouble(granted: true), sharing);

        // Act
        Action act = () => subject.Demand(Share);

        // Assert
        await Assert.That(act).ThrowsExactly<CapabilityDeniedException>();
        await Assert.That((shared.Requests, sharing.Requests)).IsEqualTo((0, 0));
    }

    /// <summary>
    /// The production budget lets the burst through, refuses the next sharing call and keeps serving other actions.
    /// </summary>
    [Test]
    public async Task Demand_ProductionBudget_AllowsTheBurstThenRefusesSharingAlone()
    {
        // Arrange
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization(null));
        for (var call = 0; call < RateLimitedAuthorization.ShareBurst; call++)
        {
            subject.Demand(Share);
        }

        // Act
        Action share = () => subject.Demand(Share);
        Action write = () => subject.Demand("index.write");
        Action publish = () => subject.Demand("reviews.publish");

        // Assert
        ShareBudgetExceededException refusal = (await Assert.That(share).ThrowsExactly<ShareBudgetExceededException>())!;
        await Assert.That(refusal.RetryAfter).IsEqualTo(RateLimitedAuthorization.ShareReplenishment);
        await Assert.That(write).ThrowsNothing();
        await Assert.That(publish).ThrowsNothing();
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
