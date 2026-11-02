using Epic.Mcp;
using Epic.Mcp.Host;
using Xunit;

namespace Epic.UnitTests;

[Trait("Boundary", "Unit")]
public sealed class SubmissionTests
{
    [Fact, Trait("Requirement", "optional-evaluation")]
    public async Task EvaluateAsync_ModuleAbsent_DoesNotInvokeAvailableEvaluator()
    {
        var evaluator = new EvaluatorDouble((_, _) => throw new InvalidOperationException("Disabled evaluator was called."));
        var subject = new PromptSubmissionPipeline(Registry([]), new CapabilityAuthorization(null), evaluator);

        var result = await subject.EvaluateAsync("caller prompt 17", CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, evaluator.Calls);
    }

    [Fact, Trait("Requirement", "optional-evaluation")]
    public async Task EvaluateAsync_PermissionDenied_DoesNotInvokeEvaluator()
    {
        var evaluator = new EvaluatorDouble((_, _) => throw new InvalidOperationException("Denied evaluator was called."));
        var subject = new PromptSubmissionPipeline(Registry([PromptModule()]), new CapabilityAuthorization(""), evaluator);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => subject.EvaluateAsync("caller prompt 17", CancellationToken.None).AsTask());

        Assert.Equal(0, evaluator.Calls);
    }

    [Fact, Trait("Requirement", "optional-evaluation")]
    public async Task EvaluateAsync_PendingEvaluator_WaitsAndForwardsLinkedToken()
    {
        using var caller = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(caller.Token);
        var completion = new TaskCompletionSource<PromptEvaluationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var expected = new PromptEvaluationResult(0.731, ["diagnostic 29"]);
        var evaluator = new EvaluatorDouble((request, token) =>
        {
            Assert.Equal("caller prompt 17", request.Prompt);
            Assert.Equal(linked.Token, token);
            return new(completion.Task);
        });
        var subject = new PromptSubmissionPipeline(Registry([PromptModule()]), new CapabilityAuthorization(null), evaluator);

        var pending = subject.EvaluateAsync("caller prompt 17", linked.Token);

        Assert.False(pending.IsCompleted);
        completion.SetResult(expected);
        Assert.Same(expected, await pending);
        Assert.Equal(1, evaluator.Calls);
    }

    [Fact, Trait("Requirement", "optional-evaluation")]
    public async Task EvaluateAsync_EvaluatorFails_PreservesOriginalException()
    {
        var expected = new IOException("evaluation-29");
        var evaluator = new EvaluatorDouble((_, _) => ValueTask.FromException<PromptEvaluationResult>(expected));
        var subject = new PromptSubmissionPipeline(Registry([PromptModule()]), new CapabilityAuthorization(null), evaluator);

        var error = await Assert.ThrowsAsync<IOException>(() => subject.EvaluateAsync("caller prompt 17", CancellationToken.None).AsTask());

        Assert.Same(expected, error);
        Assert.Equal(1, evaluator.Calls);
    }

    private static IMcpModule PromptModule() => new ModuleDouble("prompt-assistance",
        [new("tool", "prompt_evaluate")], [new("prompt.evaluate", "prompt_evaluate")]);

    private static CapabilityRegistry Registry(IMcpModule[] modules)
    {
        var registry = new CapabilityRegistry(modules, new CapabilityAuthorization(null));
        registry.MarkReady();
        return registry;
    }
}
