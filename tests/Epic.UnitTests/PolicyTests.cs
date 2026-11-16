using System.Threading.RateLimiting;
using Epic.Mcp;
using Epic.Mcp.Host;
using ModelContextProtocol;
using Xunit;

namespace Epic.UnitTests;

[Trait("Boundary", "Unit")]
public sealed class PolicyTests
{
    [Theory, Trait("Requirement", "authorization")]
    [InlineData(null, "index.read", true)]
    [InlineData("", "index.read", false)]
    [InlineData(" index.read , reviews.read ", "reviews.read", true)]
    [InlineData("index.read", "Index.Read", false)]
    [InlineData("*", "index.read", true)]
    [InlineData(" * ", "reviews.register", true)]
    [InlineData("none", "index.read", false)]
    [InlineData(" none ", "reviews.register", false)]
    public void Allows_PermissionConfiguration_ReturnsExactDecision(string? configured, string action, bool expected)
    {
        var subject = new CapabilityAuthorization(configured);

        var result = subject.Allows(action);

        Assert.Equal(expected, result);
    }

    [Theory, Trait("Requirement", "authorization")]
    [InlineData(null, "every selected action is permitted")]
    [InlineData("*", "every selected action is permitted")]
    [InlineData("", "no action is permitted")]
    [InlineData("none", "no action is permitted")]
    [InlineData("reviews.read, index.read", "permitted actions: index.read, reviews.read")]
    public void Policy_PermissionConfiguration_DescribesTheEffectivePolicy(string? configured, string expected)
    {
        Assert.Equal(expected, new CapabilityAuthorization(configured).Policy);
    }

    [Fact, Trait("Requirement", "authorization")]
    public void Demand_PermissionDenied_DoesNotAcquireBudget()
    {
        var limiter = new LimiterDouble(true);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization(""), limiter);

        CapabilityDeniedException denied = Assert.Throws<CapabilityDeniedException>(() => subject.Demand("index.read"));
        Assert.Equal("index.read", denied.Action);

        Assert.Empty(limiter.Requests);
    }

    [Theory, Trait("Requirement", "rate-budget")]
    [InlineData(true)]
    [InlineData(false)]
    public void Demand_BudgetDecision_AcquiresOnePermitAndDisposesLease(bool granted)
    {
        var limiter = new LimiterDouble(granted);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization("index.read"), limiter);

        Exception? error = Record.Exception(() => subject.Demand("index.read"));

        Assert.Equal(new[] { 1 }, limiter.Requests);
        Assert.Equal(1, limiter.Lease.Disposals);
        Assert.Equal(granted ? null : typeof(OperationBudgetExceededException), error?.GetType());
        Assert.Equal(granted ? null : OperationBudgetExceededException.Text, error?.Message);
        Assert.True(granted || error is McpException);
    }

    [Theory, Trait("Requirement", "feature-validation")]
    [InlineData("tool")]
    [InlineData("resource")]
    [InlineData("prompt")]
    public void ValidateFeatures_DuplicatePrimitive_RejectsBeforeLifecycle(string kind)
    {
        IMcpModule[] modules = [new ModuleDouble("alpha", [new(kind, "same")]), new ModuleDouble("beta", [new(kind, "same")])];

        ModuleException error = Assert.Throws<ModuleException>(() => ModuleComposition.ValidateFeatures(modules));

        Assert.Equal("MOD021", error.Code);
    }

    [Fact, Trait("Requirement", "feature-validation")]
    public void ValidateFeatures_SameNameAcrossDifferentKinds_AcceptsIndependentPrimitives()
    {
        IMcpModule[] modules = [new ModuleDouble("alpha", [new("tool", "same")]), new ModuleDouble("beta", [new("resource", "same")])];

        Exception? error = Record.Exception(() => ModuleComposition.ValidateFeatures(modules));

        Assert.Null(error);
    }

    [Theory, Trait("Requirement", "feature-validation")]
    [InlineData("unknown", "valid")]
    [InlineData("tool", " ")]
    public void ValidateFeatures_InvalidDescriptor_RejectsComposition(string kind, string name)
    {
        var module = new ModuleDouble("alpha", [new(kind, name)]);

        ModuleException error = Assert.Throws<ModuleException>(() => ModuleComposition.ValidateFeatures([module]));

        Assert.Equal("MOD021", error.Code);
    }

    [Fact, Trait("Requirement", "feature-validation")]
    public void ValidateFeatures_CapabilityHasNoPrimitive_RejectsComposition()
    {
        var module = new ModuleDouble("alpha", [], [new("alpha.read", "missing")]);

        ModuleException error = Assert.Throws<ModuleException>(() => ModuleComposition.ValidateFeatures([module]));

        Assert.Equal("MOD021", error.Code);
    }

    private sealed class LimiterDouble(bool granted) : RateLimiter
    {
        internal List<int> Requests { get; } = [];
        internal LeaseDouble Lease { get; } = new(granted);
        public override TimeSpan? IdleDuration => null;
        public override RateLimiterStatistics? GetStatistics() => null;
        protected override RateLimitLease AttemptAcquireCore(int permitCount) { Requests.Add(permitCount); return Lease; }
        protected override ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Synchronous permission checks must not queue.");
    }

    private sealed class LeaseDouble(bool granted) : RateLimitLease
    {
        internal int Disposals { get; private set; }
        public override bool IsAcquired => granted;
        public override IEnumerable<string> MetadataNames => [];
        public override bool TryGetMetadata(string metadataName, out object? metadata) { metadata = null; return false; }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Disposals++;
            }
        }
    }
}
