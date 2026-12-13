using Epic.Index;
using Epic.Mcp;
using Epic.Modules.Index.Pairing;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Stands for the pairing of the two storages: it answers what a test scripts and records the order of the calls.
/// </summary>
/// <remarks>
/// The session records the question to the person in the same list, so a test reads from one list that nothing was
/// sent before the yes. A publish that a test does not script sends each thing of the plan, calls
/// <c>beforeHostWrite</c> before each, and stops where that refuses, as the pairing does.
/// </remarks>
internal sealed class ScriptedIndexPairing : IIndexPairing
{
    /// <summary>
    /// How <see cref="Calls"/> names a comparison.
    /// </summary>
    internal const string Compared = "compare";

    /// <summary>
    /// How <see cref="Calls"/> names a comparison with the plan from the same reading.
    /// </summary>
    internal const string ComparedWithPlan = "compare with plan";

    /// <summary>
    /// How <see cref="Calls"/> names a fetch.
    /// </summary>
    internal const string Fetched = "fetch";

    /// <summary>
    /// How <see cref="Calls"/> names the computation of a plan.
    /// </summary>
    internal const string Planned = "plan";

    /// <summary>
    /// How <see cref="Calls"/> names a publish.
    /// </summary>
    internal const string Published = "publish";

    /// <summary>
    /// How <see cref="Calls"/> names the question to the person.
    /// </summary>
    internal const string Asked = "ask";

    private readonly Lock _lock = new();
    private readonly List<string> _calls = [];

    /// <summary>
    /// Gets or sets how a comparison is answered.
    /// </summary>
    internal Func<IndexComparison> Compare { get; set; } = () => TransferSamples.Compare();

    /// <summary>
    /// Gets or sets how a fetch is answered.
    /// </summary>
    internal Func<IndexTransfer> Fetch { get; set; } = () => TransferSamples.Run([TransferSamples.OfDocument()]);

    /// <summary>
    /// Gets or sets how a plan is computed.
    /// </summary>
    internal Func<PublishPlan> Plan { get; set; } = () => TransferSamples.Plan();

    /// <summary>
    /// Makes a pairing over a host that holds what the sample plan sent, so a plan computed now is another one.
    /// </summary>
    /// <returns>The pairing.</returns>
    internal static ScriptedIndexPairing AfterThePublish() => new() { Plan = () => TransferSamples.Plan([], digest: new string('B', 64)) };

    /// <summary>
    /// Gets or sets how a publish is answered.
    /// </summary>
    internal Func<PublishPlan, Action, IndexTransfer> Publish { get; set; } = Send;

    /// <summary>
    /// Gets the calls in order, with the questions to the person between them.
    /// </summary>
    internal IReadOnlyList<string> Calls
    {
        get
        {
            lock (_lock)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>
    /// Gets the index, the dossier and the choice of the last comparison, fetch or plan.
    /// </summary>
    internal (IndexDestination Index, Guid? DossierId, bool Choice)? Scope { get; private set; }

    /// <summary>
    /// Gets the plan of the last publish.
    /// </summary>
    internal PublishPlan? Sent { get; private set; }

    /// <summary>
    /// Adds an event to <see cref="Calls"/>.
    /// </summary>
    /// <param name="name">What happened.</param>
    internal void Record(string name)
    {
        lock (_lock)
        {
            _calls.Add(name);
        }
    }

    /// <inheritdoc/>
    public Task<IndexComparison> CompareAsync(IndexDestination index, Guid? dossierId, CancellationToken cancellationToken) =>
        AnswerAsync(Compared, (index, dossierId, false), Compare);

    /// <inheritdoc/>
    /// <remarks>
    /// It is one reading of the two places and one call in <see cref="Calls"/>. The answer is the plan of the test with
    /// its comparison, or the comparison of the test alone when its plan says that this PC does not hold the index.
    /// </remarks>
    public Task<ComparedPlan> CompareWithPlanAsync(IndexDestination index, Guid? dossierId, bool publishMine, CancellationToken cancellationToken) =>
        AnswerAsync(ComparedWithPlan, (index, dossierId, publishMine), () =>
        {
            try
            {
                PublishPlan plan = Plan();
                return new ComparedPlan(plan.Comparison, plan);
            }
            catch (IndexNotFoundException)
            {
                return new ComparedPlan(Compare(), null);
            }
        });

    /// <inheritdoc/>
    public Task<IndexTransfer> FetchAsync(IndexDestination index, Guid? dossierId, bool takeHost, CancellationToken cancellationToken) =>
        AnswerAsync(Fetched, (index, dossierId, takeHost), Fetch);

    /// <inheritdoc/>
    public Task<PublishPlan> PlanAsync(IndexDestination index, Guid? dossierId, bool publishMine, CancellationToken cancellationToken) =>
        AnswerAsync(Planned, (index, dossierId, publishMine), Plan);

    /// <inheritdoc/>
    public Task<IndexTransfer> PublishAsync(PublishPlan plan, Action beforeHostWrite, CancellationToken cancellationToken)
    {
        Sent = plan;
        return AnswerAsync(Published, Scope, () => Publish(plan, beforeHostWrite));
    }

    private async Task<T> AnswerAsync<T>(string name, (IndexDestination Index, Guid? DossierId, bool Choice)? scope, Func<T> answer)
    {
        Record(name);
        Scope = scope;
        // A failure reaches the tool through the task, as it does from a storage.
        await Task.Yield();
        return answer();
    }

    private static IndexTransfer Send(PublishPlan plan, Action beforeHostWrite)
    {
        var steps = new List<TransferStep>();
        Exception? stopped = null;
        foreach (TransferStep step in plan.WouldSend)
        {
            try
            {
                if (stopped is null)
                {
                    beforeHostWrite();
                }
            }
            catch (Exception refusal) when (refusal is IBudgetRefusal or CapabilityDeniedException)
            {
                stopped = refusal;
            }

            steps.Add(stopped is null ? step : step with { Fate = TransferFate.Left, Reason = "The run stopped before it.", Revision = null });
        }

        return new(plan.Index, plan.DossierId, [.. steps, .. plan.WouldLeave], stopped);
    }
}
