using Epic.Mcp;
using Epic.PromptAssistance;
using Xunit;

namespace Epic.UnitTests;

[Trait("Boundary", "Unit")]
public sealed class PromptTests
{
    [Theory, Trait("Requirement", "prompt-rules")]
    [InlineData("Write a TEST", "State the expected behavior and the evidence that will verify it.")]
    [InlineData("Describe the change", "State the goal, relevant context, constraints and the expected output.")]
    public void SelectInstruction_ValidPrompt_ReturnsExpectedSingleLine(string prompt, string expected)
    {
        var subject = new PromptService();

        var result = subject.SelectInstruction(prompt);

        Assert.Equal(expected, result);
        Assert.DoesNotContain("\r", result);
        Assert.DoesNotContain("\n", result);
    }

    [Theory, Trait("Requirement", "prompt-rules")]
    [InlineData("abc", 0.0, new[] { "Add enough context to make the task specific.", "Describe how success will be verified.", "Specify the expected output." })]
    [InlineData("test", 0.333, new[] { "Add enough context to make the task specific.", "Specify the expected output." })]
    [InlineData("output", 0.333, new[] { "Add enough context to make the task specific.", "Describe how success will be verified." })]
    [InlineData("test output", 0.667, new[] { "Add enough context to make the task specific." })]
    [InlineData("123456789012345678901234567890123456789", 0.0, new[] { "Add enough context to make the task specific.", "Describe how success will be verified.", "Specify the expected output." })]
    [InlineData("1234567890123456789012345678901234567890", 0.333, new[] { "Describe how success will be verified.", "Specify the expected output." })]
    [InlineData("Please VERIFY this defined behavior and RETURN the requested output.", 1.0, new string[] { })]
    public async Task EvaluateAsync_RuleCombination_ReturnsIndependentExpectedScoreAndDiagnostics(string prompt, double score, string[] diagnostics)
    {
        var subject = new PromptService();

        var result = await subject.EvaluateAsync(new(prompt), CancellationToken.None);

        Assert.Equal(score, result.Score);
        Assert.Equal(diagnostics, result.Diagnostics);
    }

    [Theory, Trait("Requirement", "prompt-rules")]
    [InlineData(null, typeof(ArgumentNullException))] [InlineData("", typeof(ArgumentException))] [InlineData(" ", typeof(ArgumentException))]
    public async Task EvaluateAsync_BlankPrompt_RejectsWithoutRecordingMetrics(string? prompt, Type expectedType)
    {
        var subject = new PromptService();

        var error = await Record.ExceptionAsync(() => subject.EvaluateAsync(new(prompt!), CancellationToken.None).AsTask());
        Assert.Equal(expectedType, error!.GetType());

        Assert.Equal(new EfficiencyMetrics(0, 0, 0), subject.Metrics());
    }

    [Fact, Trait("Requirement", "prompt-rules")]
    public async Task EvaluateAsync_OverLimitPrompt_RejectsWithoutRecordingMetrics()
    {
        var subject = new PromptService();

        var error = await Assert.ThrowsAsync<ArgumentException>(() => subject.EvaluateAsync(new(new string('x', 100001)), CancellationToken.None).AsTask());

        Assert.Contains("100,000", error.Message, StringComparison.Ordinal);
        Assert.Equal(new EfficiencyMetrics(0, 0, 0), subject.Metrics());
    }

    [Fact, Trait("Requirement", "prompt-rules")]
    public async Task EvaluateAsync_ExactLimitPrompt_AcceptsInput()
    {
        var subject = new PromptService();

        var result = await subject.EvaluateAsync(new(new string('x', 100000)), CancellationToken.None);

        Assert.Equal(0.333, result.Score);
        Assert.Equal(new EfficiencyMetrics(1, 100000, 0.333), subject.Metrics());
    }

    [Fact, Trait("Requirement", "prompt-metrics")]
    public async Task EvaluateAsync_UnicodePrompt_CountsUtf16Units()
    {
        var subject = new PromptService();

        await subject.EvaluateAsync(new("😀"), CancellationToken.None);

        Assert.Equal(new EfficiencyMetrics(1, 2, 0), subject.Metrics());
    }

    [Fact, Trait("Requirement", "prompt-metrics")]
    public async Task EvaluateAsync_ConcurrentCalls_RecordsExactTotals()
    {
        var subject = new PromptService();
        var request = new PromptEvaluationRequest("test output");

        var results = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => subject.EvaluateAsync(request, CancellationToken.None).AsTask()));

        Assert.Equal(100, results.Length);
        Assert.All(results, result => Assert.Equal(0.667, result.Score));
        var metrics = subject.Metrics();
        Assert.Equal(100, metrics.Evaluations);
        Assert.Equal(1100, metrics.Characters);
        Assert.Equal(0.667, metrics.AverageScore, precision: 12);
    }

    [Fact, Trait("Requirement", "prompt-metrics")]
    public async Task EvaluateAsync_CancelledCaller_DoesNotRecordMetrics()
    {
        var subject = new PromptService();
        using var caller = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(caller.Token);
        caller.Cancel();

        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => subject.EvaluateAsync(new("test output"), linked.Token).AsTask());

        Assert.Equal(linked.Token, error.CancellationToken);
        Assert.Equal(new EfficiencyMetrics(0, 0, 0), subject.Metrics());
    }
}
