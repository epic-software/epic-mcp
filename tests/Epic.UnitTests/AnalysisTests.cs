using Epic.Analysis;
using Xunit;

namespace Epic.UnitTests;

[Trait("Boundary", "Unit")]
public sealed class AnalysisTests
{
    [Fact, Trait("Requirement", "analysis-orchestration")]
    public async Task AnalyzeAsync_EngineResult_PreservesIssuesAndForwardsRequestAndToken()
    {
        var request = new AnalysisRequest("class Subject17 {}");
        IReadOnlyList<AnalysisIssue> expected = [new("ISSUE-29", "Message 31", "Warning", 43, 47)];
        using var caller = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(caller.Token);
        var engine = new AnalyzerDouble((received, token) =>
        {
            Assert.Same(request, received);
            Assert.Equal(linked.Token, token);
            return ValueTask.FromResult(expected);
        });
        var subject = new AnalysisService(engine);

        var result = await subject.AnalyzeAsync(request, linked.Token);

        Assert.Same(expected, result.Issues);
        Assert.True(Guid.TryParseExact(result.Id, "N", out _));
        Assert.Same(result, subject.Get(result.Id));
        Assert.Equal(1, engine.FactoryCalls);
        Assert.Equal(1, engine.AnalysisCalls);
    }

    [Fact, Trait("Requirement", "analysis-orchestration")]
    public async Task AnalyzeAsync_PendingEngine_DoesNotRetainUnfinishedResult()
    {
        var completion = new TaskCompletionSource<IReadOnlyList<AnalysisIssue>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var subject = new AnalysisService(new AnalyzerDouble((_, _) => new(completion.Task)));

        var pending = subject.AnalyzeAsync(new("class Subject17 {}"), CancellationToken.None);

        Assert.False(pending.IsCompleted);
        Assert.Empty(subject.Recent());
        completion.SetResult([]);
        var result = await pending;
        Assert.Same(result, Assert.Single(subject.Recent()));
    }

    [Fact, Trait("Requirement", "analysis-orchestration")]
    public async Task AnalyzeAsync_EngineFailure_PreservesExceptionAndRetainsNothing()
    {
        var expected = new IOException("engine-17");
        var subject = new AnalysisService(new AnalyzerDouble((_, _) => ValueTask.FromException<IReadOnlyList<AnalysisIssue>>(expected)));

        var error = await Assert.ThrowsAsync<IOException>(() => subject.AnalyzeAsync(new("class Subject17 {}"), CancellationToken.None).AsTask());

        Assert.Same(expected, error);
        Assert.Empty(subject.Recent());
    }

    [Fact, Trait("Requirement", "analysis-orchestration")]
    public async Task AnalyzeAsync_CallerCancelsPendingEngine_PropagatesLinkedCancellation()
    {
        using var caller = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(caller.Token);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource<IReadOnlyList<AnalysisIssue>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var subject = new AnalysisService(new AnalyzerDouble((request, token) =>
        {
            Assert.Equal("class Subject17 {}", request.Code);
            Assert.Equal(linked.Token, token);
            started.SetResult();
            return new(never.Task.WaitAsync(token));
        }));
        var pending = subject.AnalyzeAsync(new("class Subject17 {}"), linked.Token).AsTask();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        caller.Cancel();

        var error = await Assert.ThrowsAsync<TaskCanceledException>(() => pending);
        Assert.Equal(linked.Token, error.CancellationToken);
        Assert.Empty(subject.Recent());
    }

    [Fact, Trait("Requirement", "analysis-retention")]
    public async Task AnalyzeAsync_RetentionLimitExceeded_EvictsOldestCompletedResult()
    {
        var subject = new AnalysisService(new AnalyzerDouble((_, _) => ValueTask.FromResult<IReadOnlyList<AnalysisIssue>>([])));
        var first = await subject.AnalyzeAsync(new("class First17 {}"), CancellationToken.None);
        await Task.WhenAll(Enumerable.Range(0, 255).Select(index =>
            subject.AnalyzeAsync(new($"class Existing{index} {{}}"), CancellationToken.None).AsTask()));

        var last = await subject.AnalyzeAsync(new("class Last29 {}"), CancellationToken.None);

        Assert.Null(subject.Get(first.Id));
        Assert.Same(last, subject.Get(last.Id));
        Assert.Equal(256, subject.Recent().Count);
    }
}
