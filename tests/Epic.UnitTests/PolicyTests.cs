using System.Threading.RateLimiting;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Epic.UnitTests;

[Property("Boundary", "Unit")]
public sealed class PolicyTests
{
    private static Action<IEnumerable<IMcpModule>> Sut => ModuleComposition.ValidateFeatures;

    [Test, Property("Requirement", "authorization")]
    [Arguments(null, "index.read", true)]
    [Arguments("", "index.read", false)]
    [Arguments(" index.read , reviews.read ", "reviews.read", true)]
    [Arguments("index.read", "Index.Read", false)]
    [Arguments("*", "index.read", true)]
    [Arguments(" * ", "reviews.register", true)]
    [Arguments("none", "index.read", false)]
    [Arguments(" none ", "reviews.register", false)]
    public async Task Allows_PermissionConfiguration_ReturnsExactDecision(string? configured, string action, bool expected)
    {
        // Arrange
        var subject = new CapabilityAuthorization(configured);

        // Act
        var result = subject.Allows(action);

        // Assert
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test, Property("Requirement", "authorization")]
    [Arguments(null, "every selected action is permitted")]
    [Arguments("*", "every selected action is permitted")]
    [Arguments("", "no action is permitted")]
    [Arguments("none", "no action is permitted")]
    [Arguments("reviews.read, index.read", "permitted actions: index.read, reviews.read")]
    public async Task Policy_PermissionConfiguration_DescribesTheEffectivePolicy(string? configured, string expected)
    {
        // Arrange

        // Act
        var actual = new CapabilityAuthorization(configured).Policy;

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    [Test, Property("Requirement", "authorization")]
    public async Task Demand_PermissionDenied_DoesNotAcquireBudget()
    {
        // Arrange
        var limiter = new LimiterDouble(true);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization(""), limiter);

        // Act
        Action act = () => subject.Demand("index.read");

        // Assert
        CapabilityDeniedException denied = (await Assert.That(act).ThrowsExactly<CapabilityDeniedException>())!;
        await Assert.That(denied.Action).IsEqualTo("index.read");

        await Assert.That(limiter.Requests).IsEmpty();
    }

    [Test, Property("Requirement", "rate-budget")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Demand_BudgetDecision_AcquiresOnePermitAndDisposesLease(bool granted)
    {
        // Arrange
        var limiter = new LimiterDouble(granted);
        using var subject = new RateLimitedAuthorization(new CapabilityAuthorization("index.read"), limiter);

        // Act
        Action demand = () => subject.Demand("index.read");

        // Assert
        if (granted)
        {
            await Assert.That(demand).ThrowsNothing();
        }
        else
        {
            await Assert.That(demand).Throws<OperationBudgetExceededException>();
        }

        await Assert.That(limiter.Requests).IsEquivalentTo(new[] { 1 }, CollectionOrdering.Matching);
        await Assert.That(limiter.Lease.Disposals).IsEqualTo(1);
    }

    /// <summary>
    /// An operation with its own response format gets the budget refusal classified, before the operation runs.
    /// </summary>
    [Test, Property("Requirement", "rate-budget")]
    public async Task RunAsync_BudgetRefusesBeforeDispatch_FormatsTheKnownRefusal()
    {
        // Arrange
        using var authorization = new RateLimitedAuthorization(new CapabilityAuthorization("index.write"), new LimiterDouble(false));
        var envelope = new ToolEnvelope("Access denied", _ => null);
        var called = false;
        ToolFailure? refusal = null;

        // Act
        string result = await envelope.RunAsync(authorization, ["index.write"], () =>
        {
            called = true;
            return ValueTask.FromResult("done");
        }, (failure, _) =>
        {
            refusal = failure;
            return failure.Message;
        });

        // Assert
        await Assert.That(called).IsFalse();
        await Assert.That(refusal?.Failure).IsEqualTo(ModuleFailure.Throttled);
        await Assert.That(refusal?.Code).IsEqualTo(ModuleErrorCodes.Throttled);
        await Assert.That(refusal?.WriteOutcome).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(result).IsEqualTo(OperationBudgetExceededException.Text);
    }

    /// <summary>
    /// A spent operation budget refuses a synchronous call before it runs and tells the caller nothing was written,
    /// also when the tool only reads.
    /// </summary>
    /// <param name="writes">Whether the tool can change state.</param>
    [Test, Property("Requirement", "rate-budget")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Run_BudgetSpent_ReturnsRejectedWriteOutcome(bool writes)
    {
        // Arrange
        using var authorization = new RateLimitedAuthorization(new CapabilityAuthorization("index.write"), new LimiterDouble(false));
        var envelope = new ToolEnvelope("Access denied", _ => null);
        var called = false;

        // Act
        CallToolResult result = envelope.Run(authorization, ["index.write"], writes, () =>
        {
            called = true;
            return ToolResults.Ok(new { });
        });

        // Assert
        await Assert.That(called).IsFalse();
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(ModuleErrorCodes.Throttled);
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(((TextContentBlock)result.Content.Single()).Text).IsEqualTo(OperationBudgetExceededException.Text);
    }

    /// <summary>
    /// A denied capability is a refusal the caller may be told about; only a tool that writes states an outcome.
    /// </summary>
    /// <param name="writes">Whether the tool can change state.</param>
    /// <param name="expected">The write outcome the refusal states.</param>
    [Test, Property("Requirement", "authorization")]
    [Arguments(true, WriteOutcome.Rejected)]
    [Arguments(false, null)]
    public async Task Run_CapabilityDenied_ReturnsTheDeniedMessage(bool writes, WriteOutcome? expected)
    {
        // Arrange
        var authorization = new CapabilityAuthorization("index.read");
        var envelope = new ToolEnvelope("Access denied", _ => null);

        // Act
        CallToolResult result = envelope.Run(authorization, ["index.read", "index.write"], writes, () => ToolResults.Ok(new { }));

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(ModuleErrorCodes.Forbidden);
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(expected);
        await Assert.That(((TextContentBlock)result.Content.Single()).Text).IsEqualTo("Access denied");
    }

    /// <summary>
    /// The module's classifier alone decides the code of a failure, and the envelope derives the write outcome from it.
    /// </summary>
    /// <param name="failure">The classification the module gives the failure.</param>
    /// <param name="writes">Whether the tool can change state.</param>
    /// <param name="code">The stable code on the wire.</param>
    /// <param name="expected">The write outcome the failure states.</param>
    [Test, Property("Requirement", "failure-contract")]
    [Arguments(ModuleFailure.Validation, true, "MOD103", WriteOutcome.Rejected)]
    [Arguments(ModuleFailure.NotFound, true, "MOD104", WriteOutcome.Rejected)]
    [Arguments(ModuleFailure.Conflict, true, "MOD105", WriteOutcome.Rejected)]
    [Arguments(ModuleFailure.Unavailable, true, "MOD101", WriteOutcome.Rejected)]
    [Arguments(ModuleFailure.OutcomeUnknown, true, "MOD102", WriteOutcome.Unknown)]
    [Arguments(ModuleFailure.Validation, false, "MOD103", null)]
    [Arguments(ModuleFailure.Unavailable, false, "MOD101", null)]
    public async Task Run_ClassifiedFailure_StatesItsCodeAndWriteOutcome(ModuleFailure failure, bool writes, string code, WriteOutcome? expected)
    {
        // Arrange
        var authorization = new CapabilityAuthorization("*");
        var envelope = new ToolEnvelope("Access denied", error =>
            error is FormatException ? new ModuleOperationFailure(failure, "Known: " + error.Message, error) : null);

        // Act
        CallToolResult result = envelope.Run(authorization, ["index.write"], writes, () => throw new FormatException("broken"));

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(code);
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(expected);
        await Assert.That(((TextContentBlock)result.Content.Single()).Text).IsEqualTo("Known: broken");
    }

    /// <summary>
    /// A failure the classifier does not name is a programming error and stays one, and a cancelled call is never
    /// reported as a failure of the tool, whatever the classifier says.
    /// </summary>
    [Test, Property("Requirement", "failure-contract")]
    public async Task RunAsync_UnclassifiedFailureOrCancellation_Propagates()
    {
        // Arrange
        var authorization = new CapabilityAuthorization("*");
        var envelope = new ToolEnvelope("Access denied", error =>
            error is InvalidOperationException ? null : new ModuleOperationFailure(ModuleFailure.Validation, error.Message));

        // Act
        Func<Task<CallToolResult?>> unclassified = async () =>
            await envelope.RunAsync(authorization, ["index.read"], false, () => throw new InvalidOperationException("Internal detail"));
        Func<Task<CallToolResult?>> cancelled = async () =>
            await envelope.RunAsync(authorization, ["index.read"], false, () => throw new OperationCanceledException());

        // Assert
        await Assert.That(unclassified).ThrowsExactly<InvalidOperationException>();
        await Assert.That(cancelled).ThrowsExactly<OperationCanceledException>();
    }

    /// <summary>
    /// A spent operation, publishing or sharing budget refuses an asynchronous call before it runs and tells the
    /// caller nothing was written.
    /// </summary>
    /// <param name="budget">The budget that is spent: operation for the shared one, publishing or sharing.</param>
    [Test, Property("Requirement", "rate-budget")]
    [Arguments("operation")]
    [Arguments("publishing")]
    [Arguments("sharing")]
    public async Task RunAsync_BudgetSpent_ReturnsRejectedWriteOutcome(string budget)
    {
        // Arrange
        McpException spent = budget switch
        {
            "publishing" => new PublishBudgetExceededException(TimeSpan.FromSeconds(10)),
            "sharing" => new ShareBudgetExceededException(TimeSpan.FromSeconds(3)),
            _ => new OperationBudgetExceededException()
        };
        var authorization = new SpentBudget(spent);
        var envelope = new ToolEnvelope("Access denied", _ => null);
        var called = false;

        // Act
        CallToolResult result = await envelope.RunAsync(authorization, ["reviews.publish"], true, () =>
        {
            called = true;
            return ValueTask.FromResult(ToolResults.Ok(new { }));
        });

        // Assert
        await Assert.That(called).IsFalse();
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(((TextContentBlock)result.Content.Single()).Text).IsEqualTo(spent.Message);
    }

    [Test, Property("Requirement", "feature-validation")]
    [Arguments("tool")]
    [Arguments("resource")]
    [Arguments("prompt")]
    public async Task ValidateFeatures_DuplicatePrimitive_RejectsBeforeLifecycle(string kind)
    {
        // Arrange
        IMcpModule[] modules = [new ModuleDouble("alpha", [new(kind, "same")]), new ModuleDouble("beta", [new(kind, "same")])];

        // Act
        Action act = () => Sut(modules);

        // Assert
        ModuleException error = (await Assert.That(act).ThrowsExactly<ModuleException>())!;

        await Assert.That(error.Code).IsEqualTo("MOD021");
    }

    [Test, Property("Requirement", "feature-validation")]
    public async Task ValidateFeatures_SameNameAcrossDifferentKinds_AcceptsIndependentPrimitives()
    {
        // Arrange
        IMcpModule[] modules = [new ModuleDouble("alpha", [new("tool", "same")]), new ModuleDouble("beta", [new("resource", "same")])];

        // Act
        Action act = () => Sut(modules);

        // Assert
        await Assert.That(act).ThrowsNothing();
    }

    [Test, Property("Requirement", "feature-validation")]
    [Arguments("unknown", "valid")]
    [Arguments("tool", " ")]
    public async Task ValidateFeatures_InvalidDescriptor_RejectsComposition(string kind, string name)
    {
        // Arrange
        var module = new ModuleDouble("alpha", [new(kind, name)]);

        // Act
        Action act = () => Sut([module]);

        // Assert
        ModuleException error = (await Assert.That(act).ThrowsExactly<ModuleException>())!;

        await Assert.That(error.Code).IsEqualTo("MOD021");
    }

    [Test, Property("Requirement", "feature-validation")]
    public async Task ValidateFeatures_CapabilityHasNoPrimitive_RejectsComposition()
    {
        // Arrange
        var module = new ModuleDouble("alpha", [], [new("alpha.read", "missing")]);

        // Act
        Action act = () => Sut([module]);

        // Assert
        ModuleException error = (await Assert.That(act).ThrowsExactly<ModuleException>())!;

        await Assert.That(error.Code).IsEqualTo("MOD021");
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

    private sealed class SpentBudget(McpException spent) : ICapabilityAuthorization
    {
        public bool Allows(string action) => true;
        public void Demand(string action) => throw spent;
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
