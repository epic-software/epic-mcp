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
    [InlineData(null, "analysis.analyze", true)]
    [InlineData("", "analysis.analyze", false)]
    [InlineData(" analysis.analyze , findings.read ", "findings.read", true)]
    [InlineData("analysis.analyze", "Analysis.Analyze", false)]
    public void Allows_PermissionConfiguration_ReturnsExactDecision(string? configured, string action, bool expected)
    {
        var subject = new CapabilityAuthorization(configured);

        var result = subject.Allows(action);

        Assert.Equal(expected, result);
    }

    [Fact, Trait("Requirement", "authorization")]
    public void Demand_PermissionDenied_DoesNotAcquireBudget()
    {
        var limiter = new LimiterDouble(true);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization(""), limiter);

        Assert.Throws<UnauthorizedAccessException>(() => subject.Demand("analysis.analyze"));

        Assert.Empty(limiter.Requests);
    }

    [Theory, Trait("Requirement", "rate-budget")]
    [InlineData(true)] [InlineData(false)]
    public void Demand_BudgetDecision_AcquiresOnePermitAndDisposesLease(bool granted)
    {
        var limiter = new LimiterDouble(granted);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization("analysis.analyze"), limiter);

        var error = Record.Exception(() => subject.Demand("analysis.analyze"));

        Assert.Equal(new[] { 1 }, limiter.Requests);
        Assert.Equal(1, limiter.Lease.Disposals);
        Assert.Equal(granted ? null : typeof(McpException), error?.GetType());
        Assert.Equal(granted ? null : "Request limit exceeded. Retry later.", error?.Message);
    }

    [Theory, Trait("Requirement", "feature-validation")]
    [InlineData("tool")] [InlineData("resource")] [InlineData("prompt")]
    public void ValidateFeatures_DuplicatePrimitive_RejectsBeforeLifecycle(string kind)
    {
        IMcpModule[] modules = [new ModuleDouble("alpha", [new(kind, "same")]), new ModuleDouble("beta", [new(kind, "same")])];

        var error = Assert.Throws<ModuleException>(() => ModuleComposition.ValidateFeatures(modules));

        Assert.Equal("MOD021", error.Code);
    }

    [Fact, Trait("Requirement", "feature-validation")]
    public void ValidateFeatures_SameNameAcrossDifferentKinds_AcceptsIndependentPrimitives()
    {
        IMcpModule[] modules = [new ModuleDouble("alpha", [new("tool", "same")]), new ModuleDouble("beta", [new("resource", "same")])];

        var error = Record.Exception(() => ModuleComposition.ValidateFeatures(modules));

        Assert.Null(error);
    }

    [Theory, Trait("Requirement", "feature-validation")]
    [InlineData("unknown", "valid")] [InlineData("tool", " ")]
    public void ValidateFeatures_InvalidDescriptor_RejectsComposition(string kind, string name)
    {
        var module = new ModuleDouble("alpha", [new(kind, name)]);

        var error = Assert.Throws<ModuleException>(() => ModuleComposition.ValidateFeatures([module]));

        Assert.Equal("MOD021", error.Code);
    }

    [Fact, Trait("Requirement", "feature-validation")]
    public void ValidateFeatures_CapabilityHasNoPrimitive_RejectsComposition()
    {
        var module = new ModuleDouble("alpha", [], [new("alpha.read", "missing")]);

        var error = Assert.Throws<ModuleException>(() => ModuleComposition.ValidateFeatures([module]));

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
        protected override void Dispose(bool disposing) { if (disposing) Disposals++; }
    }
}
